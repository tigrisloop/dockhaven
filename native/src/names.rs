//! The own file-name index (`Services/FileNameIndex.cs`): the folders that were read and, for each, its names and dates packed
//! into one buffer, and the search through them. C# reads the disk and keeps the file; this only holds and matches.
//! Text is UTF-16 as .NET has it, held as one byte a unit where all units fit. C# holds its lock: one call at a time for one
//! index. Nothing here may panic: there is no unwinding, a panic would end Dockhaven. So does memory that runs out where it
//! is taken for granted: each export that needs some first makes sure of the spare (`heap` in lib.rs), asks for what grows
//! with a folder through `tried` (`room` for what it keeps), and answers -1 when there is none.

use crate::heap;
use alloc::{boxed::Box, collections::BTreeMap, vec::Vec};
use core::cmp::Ordering;
use core::ops::Bound;
use core::ptr::null_mut;
use core::sync::atomic::{AtomicPtr, AtomicUsize, Ordering as Memory};

const BEST: usize = 50;
/// What `dh_names_next` and `dh_names_search` answer when there is no memory: -1 to C#.
const NO_MEMORY: usize = usize::MAX;
static LIVE: AtomicUsize = AtomicUsize::new(0);

/// Room for `count` of them: a folder's worth is asked for, never taken for granted.
fn tried<T>(count: usize) -> Option<Vec<T>> {
    let mut made = Vec::new();
    made.try_reserve_exact(count).ok()?;
    Some(made)
}

/// Room for what the index keeps: and the spare is still held, or held again, afterwards.
fn room<T>(count: usize) -> Option<Vec<T>> {
    let made = tried(count)?;
    heap::ready().then_some(made)
}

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

    /// Writes a listed folder's names anew, without those that equal `name` and, when a date is given, with it at the end.
    /// Whether the folder is listed; None when there is no memory, and then it is as it was.
    fn rewrite(&mut self, folder: &Key, name: &[u16], written: Option<i64>) -> Option<bool> {
        let Some(buffer) = self.folders.get_mut(folder) else { return Some(false) };
        let same = Key::new(name);
        let equals = |one: &Record| compare(one.name, same.text()) == Ordering::Equal;
        if written.is_none() && !records(buffer).any(|one| equals(&one)) {
            return Some(true);
        }
        let mut made = room(buffer.len() + written.map_or(0, |_| record_bytes(name)))?;
        for one in records(buffer) {
            if equals(&one) {
                self.count -= 1;
            } else {
                made.extend_from_slice(one.whole);
            }
        }
        if written.is_some_and(|written| record(name, written, &mut made)) {
            self.count += 1;
        }
        *buffer = made;
        Some(true)
    }

    /// The listing of a folder that is gone, and of all that was in it. Only listed folders wait their turn: a folder of
    /// many files costs no more than one of few. None when there is no memory: what still waits stays until the next reading.
    fn forget(&mut self, folder: &[u16]) -> Option<()> {
        let mut waiting = Vec::new();
        waiting.try_reserve(1).ok()?;
        waiting.push(Key::new(folder));
        while let Some(folder) = waiting.pop() {
            let Some(buffer) = self.folders.remove(&folder) else { continue };
            self.count -= records(&buffer).count();
            for one in records(&buffer) {
                let child = Key::new(&join(folder.text(), one.name)?);
                if self.folders.contains_key(&child) {
                    waiting.try_reserve(1).ok()?;
                    waiting.push(child);
                    if !heap::ready() {
                        return None;
                    }
                }
            }
        }
        Some(())
    }

    /// The paths of the best matches: a name that starts with the first word before the others, then the newest.
    /// Nothing when told to stop, None when there is no memory.
    fn search(&self, words: &[Vec<u16>], skip: &[Vec<u16>], stop: impl Fn() -> bool) -> Option<Vec<Vec<u16>>> {
        let fold = fold();
        let mut best: Vec<((bool, i64), Vec<u16>)> = Vec::with_capacity(BEST + 1);
        let mut name = Vec::new();
        for (folder, buffer) in &self.folders {
            if stop() {
                return Some(Vec::new());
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
                let path = join(folder.text(), one.name)?;
                if excluded(&path, skip, fold) {
                    continue;
                }
                best.insert(best.partition_point(|other| other.0 >= rank), (rank, path));
                best.truncate(BEST);
                if !heap::ready() {
                    return None;
                }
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

/// As `Path.Join`. None when there is no memory for it.
fn join(folder: Text, name: Text) -> Option<Vec<u16>> {
    let mut path = tried(folder.len() + 1 + name.len())?;
    path.extend(folder.units());
    if !path.is_empty() && name.len() != 0 && !separator(path.last()) && !separator(Some(&name.unit(0))) {
        path.push(u16::from(b'\\'));
    }
    path.extend(name.units());
    Some(path)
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

/// The case pairs, two numbers each: a letter and what it is equal to. Only the first call counts. -1: no memory.
///
/// # Safety
/// `pairs` points at `len` numbers.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_fold(pairs: *const u32, len: usize) -> i32 {
    if !heap::ready() {
        return -1;
    }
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
    0
}

/// An empty index; null when there is no memory.
#[unsafe(no_mangle)]
pub extern "system" fn dh_names_new() -> *mut Names {
    if !heap::ready() {
        return null_mut();
    }
    LIVE.fetch_add(1, Memory::AcqRel);
    Box::into_raw(Box::new(Names { folders: BTreeMap::new(), count: 0 }))
}

/// # Safety
/// `names` came from `dh_names_new` and is not used again.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_free(names: *mut Names) {
    if !names.is_null() {
        // SAFETY: the caller's promise.
        drop(unsafe { Box::from_raw(names) });
        // The spare is the index's: with the last one gone, nothing of it stays.
        if LIVE.fetch_sub(1, Memory::AcqRel) == 1 {
            heap::release();
        }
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
    if !heap::ready() {
        return -1;
    }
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
/// -1 when there is no memory, and then the listing is as it was.
///
/// # Safety
/// `names` is a live index; `folder` points at `len` units, `lengths` and `written` at `count` numbers each, `text` at as many
/// units as the lengths add up to.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_put(
    names: *mut Names, folder: *const u16, len: usize, text: *const u16, lengths: *const i32, written: *const i64, count: usize,
) -> i32 {
    // SAFETY: the caller's promise.
    let (names, folder, lengths, written) =
        unsafe { (names.as_mut(), slice(folder, len), slice(lengths, count), slice(written, count)) };
    // Windows has no longer path; `dh_names_next` writes the length into one unit.
    let Some(names) = names.filter(|_| folder.len() <= 0x7FFF) else { return 0 };
    let total = lengths.iter().map(|&length| usize::try_from(length).unwrap_or(0)).sum();
    // SAFETY: the caller's promise.
    let mut text = unsafe { slice(text, total) };
    let mut rest = text;
    let bytes = lengths.iter().filter_map(|&length| split(&mut rest, length)).map(record_bytes).sum();
    let Some(mut buffer) = room(bytes) else { return -1 };
    for (&length, &written) in lengths.iter().zip(written) {
        if let Some(name) = split(&mut text, length) {
            record(name, written, &mut buffer);
        }
    }
    names.put(folder, buffer);
    0
}

/// Adds a name to a listed folder, in place of any name that equals it. 0 when the folder is not listed, -1 when there is no
/// memory.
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
    if !heap::ready() {
        return -1;
    }
    names.rewrite(&Key::new(folder), name, Some(written)).map_or(-1, i32::from)
}

/// Takes a name out of a listed folder. -1 when there is no memory.
///
/// # Safety
/// `names` is a live index; `folder` points at `len` units, `name` at `name_len`.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_remove(
    names: *mut Names, folder: *const u16, len: usize, name: *const u16, name_len: usize,
) -> i32 {
    // SAFETY: the caller's promise.
    let (names, folder, name) = unsafe { (names.as_mut(), slice(folder, len), slice(name, name_len)) };
    let Some(names) = names else { return 0 };
    if !heap::ready() {
        return -1;
    }
    names.rewrite(&Key::new(folder), name, None).map_or(-1, |_| 0)
}

/// # Safety
/// `names` is a live index; `folder` points at `len` units.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_forget(names: *mut Names, folder: *const u16, len: usize) -> i32 {
    // SAFETY: the caller's promise.
    let (names, folder) = unsafe { (names.as_mut(), slice(folder, len)) };
    let Some(names) = names else { return 0 };
    if !heap::ready() {
        return -1;
    }
    names.forget(folder).map_or(-1, |()| 0)
}

/// The listed folder after `after` (the first when `after` is null), for saving: the length of its path, the path, then for
/// each name its length, its date (4 units, the lowest first) and the name. Returns the units of it, which are written only when
/// they fit into `room`; 0 after the last folder, -1 when there is no memory.
///
/// # Safety
/// `names` is a live index; `after` is null or points at `after_len` units, `out` at `room`.
#[unsafe(no_mangle)]
pub unsafe extern "system" fn dh_names_next(
    names: *const Names, after: *const u16, after_len: usize, out: *mut u16, room: usize,
) -> usize {
    // SAFETY: the caller's promise.
    let Some(names) = (unsafe { names.as_ref() }) else { return 0 };
    if !heap::ready() {
        return NO_MEMORY;
    }
    let found = if after.is_null() {
        names.folders.iter().next()
    } else {
        // SAFETY: the caller's promise.
        let after = Key::new(unsafe { slice(after, after_len) });
        names.folders.range((Bound::Excluded(after), Bound::Unbounded)).next()
    };
    let Some((folder, buffer)) = found else { return 0 };
    let path = folder.text();
    let units = 1 + path.len() + records(buffer).map(|one| 5 + one.name.len()).sum::<usize>();
    let Some(mut all) = tried(units) else { return NO_MEMORY };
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
/// ended with a zero. `stop` is looked at before every folder. Returns the units of the answer, written only when they fit;
/// -1 when there is no memory.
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
    if !heap::ready() {
        return NO_MEMORY;
    }
    // SAFETY: the caller's promise; read as volatile because another thread writes it.
    let told = || !stop.is_null() && unsafe { stop.read_volatile() } != 0;
    let Some(paths) = names.search(&list(words), &list(skip), told) else { return NO_MEMORY };
    let Some(mut all) = tried(paths.iter().map(|path| path.len() + 1).sum()) else { return NO_MEMORY };
    for path in paths {
        all.extend(path);
        all.push(0);
    }
    // SAFETY: the caller's promise.
    unsafe { give(&all, out, room) }
}

/// A heap that refuses: every export says so and nothing ends. One test, since the spare is one for the whole program.
#[cfg(test)]
mod tests {
    use super::*;
    use crate::heap;

    /// Runs `call` while the heap has nothing left but what the spare gives back.
    fn short<T>(call: impl FnOnce() -> T) -> T {
        heap::test::left(Some(0));
        let answer = call();
        heap::test::left(None);
        answer
    }

    fn units(text: &str) -> Vec<u16> {
        text.encode_utf16().collect()
    }

    /// `full`: with nothing left on the heap.
    fn put(names: *mut Names, folder: &[u16], name: &[u16], count: usize, full: bool) -> i32 {
        let text: Vec<u16> = name.iter().copied().cycle().take(name.len() * count).collect();
        let (lengths, written) = (alloc::vec![name.len() as i32; count], alloc::vec![1i64; count]);
        heap::test::left(full.then_some(0));
        // SAFETY: a live index and arrays of the sizes said.
        let answer = unsafe {
            dh_names_put(names, folder.as_ptr(), folder.len(), text.as_ptr(), lengths.as_ptr(), written.as_ptr(), count)
        };
        heap::test::left(None);
        answer
    }

    fn held(names: *const Names) -> (usize, usize) {
        let mut folders = 0;
        // SAFETY: a live index and a number to write to.
        let count = unsafe { dh_names_count(names, &mut folders) };
        (count, folders)
    }

    #[test]
    fn a_heap_that_refuses_gives_a_failure_code_and_ends_nothing() {
        let (folder, other, name) = (units(r"Q:\qzx"), units(r"Q:\qzx\sub"), units("qzx-a-name-of-forty-units-0123456789.txt"));
        let words = units("qzx\0");
        let mut out = alloc::vec![0u16; 4096];
        let pairs = [97u32, 65];

        // Not even the spare: each export that needs memory fails before it takes any.
        heap::release();
        // SAFETY: the pairs are two numbers.
        assert_eq!(-1, short(|| unsafe { dh_names_fold(pairs.as_ptr(), pairs.len()) }));
        assert!(short(|| dh_names_new()).is_null());

        heap::ready();
        // SAFETY: the pairs are two numbers.
        assert_eq!(0, short(|| unsafe { dh_names_fold(pairs.as_ptr(), pairs.len()) }));
        heap::ready();
        let names = short(|| dh_names_new());
        assert!(!names.is_null());

        assert_eq!(0, put(names, &folder, &name, 3, false));
        assert_eq!(0, put(names, &other, &name, 1, false));
        // SAFETY (all calls below): a live index, and pointers with the lengths of their slices.
        let has = || short(|| unsafe { dh_names_has(names, folder.as_ptr(), folder.len()) });
        let add = || short(|| unsafe { dh_names_add(names, folder.as_ptr(), folder.len(), words.as_ptr(), 3, 2) });
        let remove = |name: &[u16]| {
            short(|| unsafe { dh_names_remove(names, folder.as_ptr(), folder.len(), name.as_ptr(), name.len()) })
        };
        let mut next = || short(|| unsafe { dh_names_next(names, core::ptr::null(), 0, out.as_mut_ptr(), out.len()) });
        let mut found = alloc::vec![0u16; 4096];
        let mut search = || {
            short(|| unsafe {
                dh_names_search(names, words.as_ptr(), words.len(), core::ptr::null(), 0, core::ptr::null(), found.as_mut_ptr(), found.len())
            })
        };
        let forget = |folder: &[u16]| short(|| unsafe { dh_names_forget(names, folder.as_ptr(), folder.len()) });

        // With the spare held, what keeps nothing goes on although the heap is full.
        heap::ready();
        assert_eq!(1, has());
        heap::ready();
        assert_eq!(0, remove(&words[..3]));   // no such name
        heap::ready();
        assert!((1..4096).contains(&next()));

        // What would keep memory says no, although the request itself could be met from the spare.
        heap::ready();
        assert_eq!(-1, add());
        heap::ready();
        assert_eq!(-1, remove(&name));
        heap::ready();
        assert_eq!(-1, put(names, &folder, &name, 3, true));
        heap::ready();
        assert_eq!(usize::MAX, search());

        // Without it, each says no.
        heap::release();
        assert_eq!(-1, has());
        heap::release();
        assert_eq!(-1, add());
        heap::release();
        assert_eq!(-1, remove(&name));
        heap::release();
        assert_eq!(usize::MAX, next());
        heap::release();
        assert_eq!(usize::MAX, search());
        heap::release();
        assert_eq!(-1, put(names, &folder, &name, 3, true));
        heap::release();
        assert_eq!(-1, forget(&folder));
        assert_eq!((4, 2), held(names));

        // A folder of more than the spare: refused although the spare is held, and nothing of it is lost.
        const MANY: usize = 40_000;
        heap::ready();
        assert_eq!(-1, put(names, &folder, &name, MANY, true));
        assert_eq!((4, 2), held(names));
        let big = units(r"Q:\big");
        assert_eq!(0, put(names, &big, &name, MANY, false));
        heap::ready();
        assert_eq!(-1, short(|| unsafe { dh_names_add(names, big.as_ptr(), big.len(), words.as_ptr(), 3, 2) }));
        heap::ready();
        assert_eq!(-1, short(|| unsafe { dh_names_remove(names, big.as_ptr(), big.len(), name.as_ptr(), name.len()) }));
        heap::ready();
        assert_eq!(usize::MAX, short(|| unsafe { dh_names_next(names, core::ptr::null(), 0, core::ptr::null_mut(), 0) }));
        assert_eq!((4 + MANY, 3), held(names));

        // Forgetting a folder queues the folders under it, not every file: it needs next to nothing.
        heap::ready();
        assert_eq!(0, forget(&big));
        assert_eq!((4, 2), held(names));

        // With the last index gone the spare goes too: an index that is off holds nothing.
        heap::ready();
        unsafe { dh_names_free(names) };
        assert!(!heap::release());
    }
}
