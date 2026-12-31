//! The own file-name index (`Services/FileNameIndex.cs`): the folders that were read and, for each, its names and dates packed
//! into one buffer, and the search through them. C# reads the disk and keeps the file; this only holds and matches.
//! Text is UTF-16 as .NET has it, held as one byte a unit where all units fit. C# holds its lock: one call at a time for one
//! index. Nothing here may panic: there is no unwinding, a panic would end Dockhaven.

use alloc::{boxed::Box, collections::BTreeMap, vec::Vec};
use core::cmp::Ordering;
use core::ops::Bound;
use core::ptr::null_mut;
use core::sync::atomic::{AtomicPtr, Ordering as Memory};

const BEST: usize = 50;

/// How .NET's OrdinalIgnoreCase sees a unit: two texts are equal to it when their folded units are. Made once, from the pairs
/// C# hands over, so that no case rule of this side can differ from .NET's.
struct Fold {
    narrow: [u16; 256],
    pages: [Option<Box<[u16; 256]>>; 256],
    high: Vec<(u32, u32)>, // above U+FFFF, sorted
}

static FOLD: AtomicPtr<Fold> = AtomicPtr::new(null_mut());
static PLAIN: Fold = Fold::plain();

fn fold() -> &'static Fold {
    // SAFETY: the pointer is null or a leaked box that is never changed again.
    unsafe { FOLD.load(Memory::Acquire).as_ref() }.unwrap_or(&PLAIN)
}

impl Fold {
    const fn plain() -> Fold {
        let mut narrow = [0; 256];
        let mut i = 0;
        while i < 256 {
            narrow[i] = i as u16;
            i += 1;
        }
        Fold { narrow, pages: [const { None }; 256], high: Vec::new() }
    }

    fn unit(&self, unit: u16) -> u16 {
        match self.pages.get(usize::from(unit >> 8)) {
            Some(Some(page)) => page.get(usize::from(unit & 255)).copied().unwrap_or(unit),
            _ => unit,
        }
    }

    fn pair(&mut self, from: u32, to: u32) {
        if from > 0xFFFF {
            self.high.push((from, to));
            return;
        }
        let Some(page) = self.pages.get_mut((from >> 8) as usize) else { return };
        let page = page.get_or_insert_with(|| {
            let mut page = Box::new([0; 256]);
            for (i, unit) in page.iter_mut().enumerate() {
                *unit = (from as u16 & 0xFF00) | i as u16;
            }
            page
        });
        if let Some(unit) = page.get_mut((from & 255) as usize) {
            *unit = to as u16;
        }
        if let Some(unit) = self.narrow.get_mut(from as usize) {
            *unit = to as u16;
        }
    }
}

/// A text as it is held: one byte a unit, or two (little-endian, not aligned).
#[derive(Clone, Copy)]
struct Text<'a> {
    wide: bool,
    bytes: &'a [u8],
}

impl Text<'_> {
    fn len(&self) -> usize {
        if self.wide { self.bytes.len() / 2 } else { self.bytes.len() }
    }

    fn unit(&self, i: usize) -> u16 {
        if self.wide {
            match self.bytes.get(2 * i..2 * i + 2) {
                Some(&[a, b]) => u16::from_le_bytes([a, b]),
                _ => 0,
            }
        } else {
            self.bytes.get(i).copied().map_or(0, u16::from)
        }
    }

    fn folded(&self, i: usize, fold: &Fold) -> u16 {
        let unit = self.unit(i);
        // The second half of a letter above U+FFFF folds with its first half.
        if self.wide && (0xDC00..0xE000).contains(&unit) && i > 0 {
            let first = self.unit(i - 1);
            if (0xD800..0xDC00).contains(&first) {
                let letter = 0x10000 + ((u32::from(first) - 0xD800) << 10) + (u32::from(unit) - 0xDC00);
                if let Some(&(_, to)) = fold.high.binary_search_by_key(&letter, |pair| pair.0).ok().and_then(|at| fold.high.get(at)) {
                    return 0xDC00 | (to & 0x3FF) as u16;
                }
            }
        }
        fold.unit(unit)
    }

    fn fold_into(&self, fold: &Fold, into: &mut Vec<u16>) {
        into.clear();
        if self.wide {
            into.extend((0..self.len()).map(|i| self.folded(i, fold)));
        } else {
            into.extend(self.bytes.iter().map(|&byte| fold.narrow[usize::from(byte)]));
        }
    }

    fn units(&self) -> impl Iterator<Item = u16> + '_ {
        (0..self.len()).map(|i| self.unit(i))
    }
}

fn is_wide(units: &[u16]) -> bool {
    units.iter().any(|&unit| unit > 255)
}

fn pack(units: &[u16], wide: bool, into: &mut Vec<u8>) {
    for &unit in units {
        if wide {
            into.extend_from_slice(&unit.to_le_bytes());
        } else {
            into.push(unit as u8);
        }
    }
}

/// A folder's path. Ordered and equal without regard to case, so one folder is listed once.
struct Key {
    wide: bool,
    bytes: Box<[u8]>,
}

impl Key {
    fn new(units: &[u16]) -> Key {
        let wide = is_wide(units);
        let mut bytes = Vec::with_capacity(units.len() << usize::from(wide));
        pack(units, wide, &mut bytes);
        Key { wide, bytes: bytes.into_boxed_slice() }
    }

    fn text(&self) -> Text<'_> {
        Text { wide: self.wide, bytes: &self.bytes }
    }
}

fn compare(a: Text, b: Text) -> Ordering {
    let fold = fold();
    for i in 0..a.len().min(b.len()) {
        match a.folded(i, fold).cmp(&b.folded(i, fold)) {
            Ordering::Equal => {}
            other => return other,
        }
    }
    a.len().cmp(&b.len())
}

impl Ord for Key {
    fn cmp(&self, other: &Key) -> Ordering {
        compare(self.text(), other.text())
    }
}
impl PartialOrd for Key {
    fn partial_cmp(&self, other: &Key) -> Option<Ordering> {
        Some(self.cmp(other))
    }
}
impl PartialEq for Key {
    fn eq(&self, other: &Key) -> bool {
        self.cmp(other) == Ordering::Equal
    }
}
impl Eq for Key {}

/// One name in a folder's buffer: its date (8 bytes), its length and whether it is wide (2 bytes), its text.
struct Record<'a> {
    written: i64,
    name: Text<'a>,
    whole: &'a [u8],
}

fn records(mut buffer: &[u8]) -> impl Iterator<Item = Record<'_>> {
    core::iter::from_fn(move || {
        let written = i64::from_le_bytes(buffer.get(..8)?.try_into().ok()?);
        let head = u16::from_le_bytes(buffer.get(8..10)?.try_into().ok()?);
        let wide = head & 1 != 0;
        let end = 10 + (usize::from(head >> 1) << usize::from(wide));
        let (whole, rest) = buffer.split_at_checked(end)?;
        buffer = rest;
        Some(Record { written, name: Text { wide, bytes: whole.get(10..)? }, whole })
    })
}

/// A name of Windows has at most 255 units; one of more than 32767 cannot be written down here and is left out.
fn record(name: &[u16], written: i64, into: &mut Vec<u8>) -> bool {
    if name.len() > 0x7FFF {
        return false;
    }
    let wide = is_wide(name);
    into.extend_from_slice(&written.to_le_bytes());
    into.extend_from_slice(&(((name.len() as u16) << 1) | u16::from(wide)).to_le_bytes());
    pack(name, wide, into);
    true
}

fn record_bytes(name: &[u16]) -> usize {
    10 + (name.len() << usize::from(is_wide(name)))
}

pub struct Names {
    folders: BTreeMap<Key, Vec<u8>>,
    count: usize,
}

impl Names {
    fn put(&mut self, folder: &[u16], buffer: Vec<u8>) {
        let count = records(&buffer).count();
        let old = self.folders.insert(Key::new(folder), buffer);
        self.count = self.count + count - old.map_or(0, |old| records(&old).count());
    }

    /// Takes every name that equals this one, without regard to case, out of a listed folder.
    fn remove(&mut self, folder: &Key, name: &[u16]) {
        let Some(buffer) = self.folders.get_mut(folder) else { return };
        let name = Key::new(name);
        if !records(buffer).any(|one| compare(one.name, name.text()) == Ordering::Equal) {
            return;
        }
        let mut kept = Vec::with_capacity(buffer.len());
        for one in records(buffer) {
            if compare(one.name, name.text()) == Ordering::Equal {
                self.count -= 1;
            } else {
                kept.extend_from_slice(one.whole);
            }
        }
        *buffer = kept;
    }

    /// The listing of a folder that is gone, and of all that was in it.
    fn forget(&mut self, folder: &[u16]) {
        let mut waiting = Vec::new();
        waiting.push(Vec::from(folder));
        while let Some(folder) = waiting.pop() {
            let Some(buffer) = self.folders.remove(&Key::new(&folder)) else { continue };
            for one in records(&buffer) {
                self.count -= 1;
                let name: Vec<u16> = one.name.units().collect();
                waiting.push(join(&folder, &name));
            }
        }
    }

    /// The paths of the best matches: a name that starts with the first word before the others, then the newest.
    /// None when told to stop.
    fn search(&self, words: &[Vec<u16>], skip: &[Vec<u16>], stop: impl Fn() -> bool) -> Option<Vec<Vec<u16>>> {
        let fold = fold();
        let mut best: Vec<((bool, i64), Vec<u16>)> = Vec::with_capacity(BEST + 1);
        let mut name = Vec::new();
        for (folder, buffer) in &self.folders {
            if stop() {
                return None;
            }
            for one in records(buffer) {
                one.name.fold_into(fold, &mut name);
                if !words.iter().all(|word| contains(&name, word)) {
                    continue;
                }
                let rank = (words.first().is_some_and(|word| name.starts_with(word)), one.written);
                if best.len() == BEST && best.last().is_some_and(|worst| rank <= worst.0) {
                    continue;
                }
                let path = join(&folder.text().units().collect::<Vec<_>>(), &one.name.units().collect::<Vec<_>>());
                if excluded(&path, skip, fold) {
                    continue;
                }
                best.insert(best.partition_point(|other| other.0 >= rank), (rank, path));
                best.truncate(BEST);
            }
        }
        Some(best.into_iter().map(|(_, path)| path).collect())
    }
}

fn contains(text: &[u16], word: &[u16]) -> bool {
    let Some(&first) = word.first() else { return true };
    text.iter().enumerate().any(|(i, &unit)| unit == first && text.get(i..i + word.len()) == Some(word))
}

fn separator(unit: Option<&u16>) -> bool {
    matches!(unit, Some(&unit) if unit == u16::from(b'\\') || unit == u16::from(b'/'))
}

/// As `Path.Join`.
fn join(folder: &[u16], name: &[u16]) -> Vec<u16> {
    let mut path = Vec::with_capacity(folder.len() + 1 + name.len());
    path.extend_from_slice(folder);
    if !folder.is_empty() && !name.is_empty() && !separator(folder.last()) && !separator(name.first()) {
        path.push(u16::from(b'\\'));
    }
    path.extend_from_slice(name);
    path
}

/// As `FileSearchSettings.Excludes`; `skip` is folded already.
fn excluded(path: &[u16], skip: &[Vec<u16>], fold: &Fold) -> bool {
    if skip.is_empty() {
        return false;
    }
    let mut folded = Vec::new();
    folded_units(path, fold, &mut folded);
    skip.iter().any(|folder| {
        folded.starts_with(folder)
            && (path.len() == folder.len() || separator(folder.last()) || path.get(folder.len()) == Some(&u16::from(b'\\')))
    })
}

fn folded_units(units: &[u16], fold: &Fold, into: &mut Vec<u16>) {
    let key = Key::new(units);
    key.text().fold_into(fold, into);
}

/// The texts of a list in which every one ends with a zero, folded.
fn list(units: &[u16]) -> Vec<Vec<u16>> {
    let fold = fold();
    units
        .split_inclusive(|&unit| unit == 0)
        .map(|one| {
            let mut folded = Vec::new();
            folded_units(one.strip_suffix(&[0]).unwrap_or(one), fold, &mut folded);
            folded
        })
        .collect()
}

/// # Safety
/// `pointer` points at `len` values that stay in place for `'a`, or `len` is 0.
unsafe fn slice<'a, T>(pointer: *const T, len: usize) -> &'a [T] {
    // SAFETY: the caller's promise; a null pointer of an empty array is not read.
    if pointer.is_null() || len == 0 { &[] } else { unsafe { core::slice::from_raw_parts(pointer, len) } }
}

/// Copies `from` into the caller's buffer if it fits, and says how many units it is.
///
/// # Safety
/// `out` points at `room` units, or `room` is 0.
unsafe fn give(from: &[u16], out: *mut u16, room: usize) -> usize {
    if from.len() <= room && !out.is_null() {
        // SAFETY: `out` holds `room` units and `from` is no longer; they are not the same memory.
        unsafe { core::ptr::copy_nonoverlapping(from.as_ptr(), out, from.len()) };
    }
    from.len()
}

/// The case pairs, two numbers each: a letter and what it is equal to. Only the first call counts.
///
/// # Safety
/// `pairs` points at `len` numbers.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_fold(pairs: *const u32, len: usize) {
    let mut made = Box::new(Fold::plain());
    // SAFETY: the caller's promise.
    for pair in unsafe { slice(pairs, len) }.chunks_exact(2) {
        if let &[from, to] = pair {
            made.pair(from, to);
        }
    }
    made.high.sort_unstable();
    let made = Box::into_raw(made);
    if FOLD.compare_exchange(null_mut(), made, Memory::AcqRel, Memory::Acquire).is_err() {
        // SAFETY: it was not taken, so it is still this call's own box.
        drop(unsafe { Box::from_raw(made) });
    }
}

#[unsafe(no_mangle)]
pub extern "system" fn dh_names_new() -> *mut Names {
    Box::into_raw(Box::new(Names { folders: BTreeMap::new(), count: 0 }))
}

/// # Safety
/// `names` came from `dh_names_new` and is not used again.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_free(names: *mut Names) {
    if !names.is_null() {
        // SAFETY: the caller's promise.
        drop(unsafe { Box::from_raw(names) });
    }
}

/// How many names are held, and into `folders` how many folders are listed.
///
/// # Safety
/// `names` is a live index; `folders` points at a number.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_count(names: *const Names, folders: *mut usize) -> usize {
    // SAFETY: the caller's promise.
    let (Some(names), Some(folders)) = (unsafe { names.as_ref() }, unsafe { folders.as_mut() }) else { return 0 };
    *folders = names.folders.len();
    names.count
}

/// # Safety
/// `names` is a live index; `folder` points at `len` units.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_has(names: *const Names, folder: *const u16, len: usize) -> i32 {
    // SAFETY: the caller's promise.
    let (names, folder) = unsafe { (names.as_ref(), slice(folder, len)) };
    names.is_some_and(|names| names.folders.contains_key(&Key::new(folder))).into()
}

/// Takes the next name of `length` units off the front.
fn split<'a>(text: &mut &'a [u16], length: i32) -> Option<&'a [u16]> {
    let (name, rest) = text.split_at_checked(usize::try_from(length).unwrap_or(0))?;
    *text = rest;
    Some(name)
}

/// Lists a folder, in place of what was listed for it: `count` names one after the other in `text`, with their lengths and dates.
///
/// # Safety
/// `names` is a live index; `folder` points at `len` units, `lengths` and `written` at `count` numbers each, `text` at as many
/// units as the lengths add up to.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_put(
    names: *mut Names, folder: *const u16, len: usize, text: *const u16, lengths: *const i32, written: *const i64, count: usize,
) {
    // SAFETY: the caller's promise.
    let (names, folder, lengths, written) =
        unsafe { (names.as_mut(), slice(folder, len), slice(lengths, count), slice(written, count)) };
    // Windows has no longer path; `dh_names_next` writes the length into one unit.
    let Some(names) = names.filter(|_| folder.len() <= 0x7FFF) else { return };
    let total = lengths.iter().map(|&length| usize::try_from(length).unwrap_or(0)).sum();
    // SAFETY: the caller's promise.
    let mut text = unsafe { slice(text, total) };
    let mut rest = text;
    let room = lengths.iter().filter_map(|&length| split(&mut rest, length)).map(record_bytes).sum();
    let mut buffer = Vec::with_capacity(room);
    for (&length, &written) in lengths.iter().zip(written) {
        if let Some(name) = split(&mut text, length) {
            record(name, written, &mut buffer);
        }
    }
    names.put(folder, buffer);
}

/// Adds a name to a listed folder, in place of any name that equals it. 0 when the folder is not listed.
///
/// # Safety
/// `names` is a live index; `folder` points at `len` units, `name` at `name_len`.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_add(
    names: *mut Names, folder: *const u16, len: usize, name: *const u16, name_len: usize, written: i64,
) -> i32 {
    // SAFETY: the caller's promise.
    let (names, folder, name) = unsafe { (names.as_mut(), slice(folder, len), slice(name, name_len)) };
    let Some(names) = names else { return 0 };
    let folder = Key::new(folder);
    names.remove(&folder, name);
    let Some(buffer) = names.folders.get_mut(&folder) else { return 0 };
    if record(name, written, buffer) {
        names.count += 1;
    }
    1
}

/// # Safety
/// `names` is a live index; `folder` points at `len` units, `name` at `name_len`.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_remove(names: *mut Names, folder: *const u16, len: usize, name: *const u16, name_len: usize) {
    // SAFETY: the caller's promise.
    let (names, folder, name) = unsafe { (names.as_mut(), slice(folder, len), slice(name, name_len)) };
    if let Some(names) = names {
        names.remove(&Key::new(folder), name);
    }
}

/// # Safety
/// `names` is a live index; `folder` points at `len` units.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_forget(names: *mut Names, folder: *const u16, len: usize) {
    // SAFETY: the caller's promise.
    let (names, folder) = unsafe { (names.as_mut(), slice(folder, len)) };
    if let Some(names) = names {
        names.forget(folder);
    }
}

/// The listed folder after `after` (the first when `after` is null), for saving: the length of its path, the path, then for
/// each name its length, its date (4 units, the lowest first) and the name. Returns the units of it, which are written only when
/// they fit into `room`; 0 after the last folder.
///
/// # Safety
/// `names` is a live index; `after` is null or points at `after_len` units, `out` at `room`.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_next(
    names: *const Names, after: *const u16, after_len: usize, out: *mut u16, room: usize,
) -> usize {
    // SAFETY: the caller's promise.
    let Some(names) = (unsafe { names.as_ref() }) else { return 0 };
    let found = if after.is_null() {
        names.folders.iter().next()
    } else {
        // SAFETY: the caller's promise.
        let after = Key::new(unsafe { slice(after, after_len) });
        names.folders.range((Bound::Excluded(after), Bound::Unbounded)).next()
    };
    let Some((folder, buffer)) = found else { return 0 };
    let mut all = Vec::new();
    let path = folder.text();
    all.push(path.len() as u16);
    all.extend(path.units());
    for one in records(buffer) {
        all.push(one.name.len() as u16);
        all.extend((0..4).map(|i| (one.written >> (16 * i)) as u16));
        all.extend(one.name.units());
    }
    // SAFETY: the caller's promise.
    unsafe { give(&all, out, room) }
}

/// The paths of the best matches, each ended with a zero. `words` and `skip` (the excluded folders) are lists of texts each
/// ended with a zero. `stop` is looked at before every folder. Returns the units of the answer, written only when they fit.
///
/// # Safety
/// `names` is a live index; `words` and `skip` point at their units, `stop` at a number another thread may set, `out` at `room`.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_search(
    names: *const Names, words: *const u16, words_len: usize, skip: *const u16, skip_len: usize, stop: *const i32, out: *mut u16,
    room: usize,
) -> usize {
    // SAFETY: the caller's promise.
    let (names, words, skip) = unsafe { (names.as_ref(), slice(words, words_len), slice(skip, skip_len)) };
    let Some(names) = names else { return 0 };
    // SAFETY: the caller's promise; read as volatile because another thread writes it.
    let told = || !stop.is_null() && unsafe { stop.read_volatile() } != 0;
    let Some(paths) = names.search(&list(words), &list(skip), told) else { return 0 };
    let mut all = Vec::new();
    for path in paths {
        all.extend(path);
        all.push(0);
    }
    // SAFETY: the caller's promise.
    unsafe { give(&all, out, room) }
}
