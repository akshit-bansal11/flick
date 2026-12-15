//! Guards the NSIS capture-folder page: the config points at the copied template and the hooks,
//! the template inserts the page after the directory page, and the hooks store the choice where
//! the app reads it (`HKCU\Software\<identifier>\CaptureFolder`).

use serde_json::Value;

fn read(path: &str) -> String {
    std::fs::read_to_string(format!("{}/{path}", env!("CARGO_MANIFEST_DIR"))).unwrap()
}

fn nsis() -> Value {
    let conf: Value = serde_json::from_str(&read("tauri.conf.json")).unwrap();
    conf["bundle"]["windows"]["nsis"].clone()
}

#[test]
fn config_names_install_mode_template_and_hooks() {
    let nsis = nsis();
    assert_eq!(nsis["installMode"].as_str(), Some("currentUser"));
    for key in ["template", "installerHooks"] {
        let path = nsis[key].as_str().unwrap();
        assert!(!read(path).is_empty(), "{key} file {path} is empty");
    }
}

#[test]
fn template_inserts_the_page_after_the_directory_page() {
    let template = read(nsis()["template"].as_str().unwrap());
    let dir = template.find("!insertmacro MUI_PAGE_DIRECTORY").unwrap();
    let page = template
        .find("!insertmacro FLICK_CAPTURE_FOLDER_PAGE")
        .unwrap();
    let start_menu = template.find("!insertmacro MUI_PAGE_STARTMENU").unwrap();
    assert!(dir < page && page < start_menu);
    // The template still includes the hooks file.
    assert!(template.contains("!include \"{{installer_hooks}}\""));
}

#[test]
fn hooks_declare_the_page_and_the_registry_value() {
    let hooks = read(nsis()["installerHooks"].as_str().unwrap());
    for needle in [
        "!macro FLICK_CAPTURE_FOLDER_PAGE",
        "Page custom CaptureFolderPage CaptureFolderLeave",
        "!macro NSIS_HOOK_POSTINSTALL",
        "!macro NSIS_HOOK_POSTUNINSTALL",
        "WriteRegStr HKCU \"Software\\${BUNDLEID}\" \"CaptureFolder\"",
        "DeleteRegValue HKCU \"Software\\${BUNDLEID}\" \"CaptureFolder\"",
    ] {
        assert!(hooks.contains(needle), "hooks.nsh lacks {needle}");
    }
}
