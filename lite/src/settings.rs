use serde::{Deserialize, Serialize};
use std::{
    fs, io,
    path::{Path, PathBuf},
};

#[derive(Clone, Debug, Default, Deserialize, PartialEq, Serialize)]
#[serde(default)]
pub struct Settings {
    pub pins: Vec<PathBuf>,
    pub top: bool,
    pub auto_hide: bool,
    pub compact: bool,
}

pub fn load(path: &Path) -> io::Result<Settings> {
    match fs::read(path) {
        Ok(bytes) => Ok(serde_json::from_slice(&bytes)?),
        Err(error) if error.kind() == io::ErrorKind::NotFound => Ok(Settings {
            pins: vec![
                std::env::var_os("WINDIR")
                    .map(PathBuf::from)
                    .unwrap_or_else(|| PathBuf::from(r"C:\Windows"))
                    .join("explorer.exe"),
            ],
            ..Settings::default()
        }),
        Err(error) => Err(error),
    }
}

pub fn save(path: &Path, settings: &Settings) -> io::Result<()> {
    let temporary = path.with_extension("tmp");
    fs::create_dir_all(path.parent().expect("settings parent"))?;
    fs::write(&temporary, serde_json::to_vec_pretty(settings)?)?;
    fs::rename(temporary, path)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn settings_round_trip_and_replace() {
        let directory =
            std::env::temp_dir().join(format!("dockhaven-lite-test-{}", std::process::id()));
        let path = directory.join("settings.json");
        assert_eq!(load(&path).unwrap().pins.len(), 1);
        let mut saved = Settings {
            pins: vec![PathBuf::from(r"C:\Example Folder\Editor.exe")],
            auto_hide: true,
            ..Settings::default()
        };
        save(&path, &saved).unwrap();
        saved.top = true;
        save(&path, &saved).unwrap();
        assert_eq!(load(&path).unwrap(), saved);
        assert!(!path.with_extension("tmp").exists());
        fs::write(&path, b"invalid").unwrap();
        assert!(load(&path).is_err());
        fs::remove_file(path).unwrap();
        fs::remove_dir(directory).unwrap();
    }
}
