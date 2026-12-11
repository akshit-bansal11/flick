//! The Settings pages Flick can open. Every URI is listed on Microsoft Learn, "Launch Windows
//! Settings" (the `ms-settings:` URI scheme reference); none is invented.

/// One Settings page: stable id, title, URI and extra search words.
pub struct Page {
    /// Stable id, used in the item id.
    pub id: &'static str,
    /// Row title.
    pub title: &'static str,
    /// `ms-settings:` URI.
    pub uri: &'static str,
    /// Extra words that find the page.
    pub aliases: &'static [&'static str],
}

const fn page(
    id: &'static str,
    title: &'static str,
    uri: &'static str,
    aliases: &'static [&'static str],
) -> Page {
    Page {
        id,
        title,
        uri,
        aliases,
    }
}

/// All pages, in a fixed order.
pub static PAGES: &[Page] = &[
    // System
    page(
        "display",
        "Display settings",
        "ms-settings:display",
        &["screen", "resolution", "brightness", "scale"],
    ),
    page(
        "sound",
        "Sound settings",
        "ms-settings:sound",
        &["audio", "volume", "speakers"],
    ),
    page(
        "volume_mixer",
        "Volume mixer",
        "ms-settings:apps-volume",
        &["app volume"],
    ),
    page(
        "notifications",
        "Notification settings",
        "ms-settings:notifications",
        &["notifications"],
    ),
    page(
        "focus",
        "Focus assist settings",
        "ms-settings:quiethours",
        &["focus", "do not disturb"],
    ),
    page(
        "power",
        "Power and sleep settings",
        "ms-settings:powersleep",
        &["power", "sleep", "battery"],
    ),
    page(
        "battery_saver",
        "Battery saver settings",
        "ms-settings:batterysaver",
        &["battery saver"],
    ),
    page(
        "storage",
        "Storage settings",
        "ms-settings:storagesense",
        &["storage", "disk space"],
    ),
    page(
        "storage_sense",
        "Storage Sense settings",
        "ms-settings:storagepolicies",
        &["storage sense", "cleanup"],
    ),
    page(
        "disks",
        "Disks and volumes",
        "ms-settings:disksandvolumes",
        &["disks", "drives", "volumes"],
    ),
    page(
        "night_light",
        "Night light settings",
        "ms-settings:nightlight",
        &["night light", "blue light"],
    ),
    page(
        "nearby_sharing",
        "Shared experiences",
        "ms-settings:crossdevice",
        &["nearby sharing", "share"],
    ),
    page(
        "multitasking",
        "Multitasking settings",
        "ms-settings:multitasking",
        &["snap", "virtual desktops"],
    ),
    page(
        "clipboard",
        "Clipboard settings",
        "ms-settings:clipboard",
        &["clipboard history"],
    ),
    page(
        "remote_desktop",
        "Remote Desktop settings",
        "ms-settings:remotedesktop",
        &["rdp", "remote desktop"],
    ),
    page(
        "about",
        "About this PC",
        "ms-settings:about",
        &["about", "device name", "specs", "version"],
    ),
    page(
        "graphics",
        "Graphics settings",
        "ms-settings:display-advancedgraphics",
        &["gpu", "graphics"],
    ),
    // Devices
    page(
        "bluetooth",
        "Bluetooth settings",
        "ms-settings:bluetooth",
        &["bluetooth", "devices"],
    ),
    page(
        "printers",
        "Printers and scanners",
        "ms-settings:printers",
        &["printer", "scanner"],
    ),
    page(
        "mouse",
        "Mouse settings",
        "ms-settings:mousetouchpad",
        &["mouse", "cursor speed"],
    ),
    page(
        "touchpad",
        "Touchpad settings",
        "ms-settings:devices-touchpad",
        &["touchpad", "trackpad"],
    ),
    page(
        "typing",
        "Typing settings",
        "ms-settings:typing",
        &["typing", "autocorrect", "spelling"],
    ),
    page(
        "autoplay",
        "AutoPlay settings",
        "ms-settings:autoplay",
        &["autoplay"],
    ),
    page("usb", "USB settings", "ms-settings:usb", &["usb"]),
    page(
        "pen",
        "Pen and Windows Ink",
        "ms-settings:pen",
        &["pen", "ink"],
    ),
    page(
        "camera",
        "Camera settings",
        "ms-settings:camera",
        &["webcam", "camera"],
    ),
    page(
        "phone_link",
        "Mobile devices",
        "ms-settings:mobile-devices",
        &["phone", "phone link"],
    ),
    // Network
    page(
        "network",
        "Network and internet",
        "ms-settings:network-status",
        &["network", "internet", "connection"],
    ),
    page(
        "wifi",
        "Wi-Fi settings",
        "ms-settings:network-wifi",
        &["wifi", "wireless"],
    ),
    page(
        "wifi_known",
        "Manage known networks",
        "ms-settings:network-wifisettings",
        &["known networks", "saved wifi"],
    ),
    page(
        "ethernet",
        "Ethernet settings",
        "ms-settings:network-ethernet",
        &["ethernet", "cable", "lan"],
    ),
    page("vpn", "VPN settings", "ms-settings:network-vpn", &["vpn"]),
    page(
        "proxy",
        "Proxy settings",
        "ms-settings:network-proxy",
        &["proxy"],
    ),
    page(
        "airplane",
        "Airplane mode settings",
        "ms-settings:network-airplanemode",
        &["airplane mode", "flight mode"],
    ),
    page(
        "hotspot",
        "Mobile hotspot",
        "ms-settings:network-mobilehotspot",
        &["hotspot", "tethering"],
    ),
    page(
        "cellular",
        "Cellular settings",
        "ms-settings:network-cellular",
        &["cellular", "sim", "mobile data"],
    ),
    page(
        "network_advanced",
        "Advanced network settings",
        "ms-settings:network-advancedsettings",
        &["adapters", "network reset"],
    ),
    // Personalisation
    page(
        "personalization",
        "Personalisation",
        "ms-settings:personalization",
        &["personalization", "personalise"],
    ),
    page(
        "background",
        "Background settings",
        "ms-settings:personalization-background",
        &["wallpaper", "background"],
    ),
    page(
        "colors",
        "Colour settings",
        "ms-settings:colors",
        &["colors", "colours", "accent"],
    ),
    page(
        "themes",
        "Themes settings",
        "ms-settings:themes",
        &["themes", "desktop icons"],
    ),
    page(
        "lock_screen",
        "Lock screen settings",
        "ms-settings:lockscreen",
        &["lock screen"],
    ),
    page(
        "taskbar",
        "Taskbar settings",
        "ms-settings:taskbar",
        &["taskbar", "auto hide", "tray"],
    ),
    page(
        "start",
        "Start settings",
        "ms-settings:personalization-start",
        &["start menu", "start"],
    ),
    page(
        "start_folders",
        "Folders on Start",
        "ms-settings:personalization-start-places",
        &["start folders"],
    ),
    page(
        "fonts",
        "Fonts settings",
        "ms-settings:fonts",
        &["fonts", "typeface"],
    ),
    page(
        "text_input",
        "Text input settings",
        "ms-settings:personalization-textinput",
        &["text input", "emoji panel"],
    ),
    page(
        "touch_keyboard",
        "Touch keyboard settings",
        "ms-settings:personalization-touchkeyboard",
        &["touch keyboard", "on-screen keyboard"],
    ),
    // Apps
    page(
        "apps",
        "Installed apps",
        "ms-settings:appsfeatures",
        &["apps", "uninstall", "programs and features"],
    ),
    page(
        "default_apps",
        "Default apps",
        "ms-settings:defaultapps",
        &["default apps", "default browser", "file associations"],
    ),
    page(
        "startup_apps",
        "Startup apps",
        "ms-settings:startupapps",
        &["startup", "autostart", "run at login"],
    ),
    page(
        "optional_features",
        "Optional features",
        "ms-settings:optionalfeatures",
        &["optional features", "windows features"],
    ),
    page(
        "offline_maps",
        "Offline maps",
        "ms-settings:maps",
        &["maps"],
    ),
    page(
        "apps_for_websites",
        "Apps for websites",
        "ms-settings:appsforwebsites",
        &["websites"],
    ),
    page(
        "video_playback",
        "Video playback settings",
        "ms-settings:videoplayback",
        &["video", "hdr"],
    ),
    // Accounts
    page(
        "your_info",
        "Your info",
        "ms-settings:yourinfo",
        &["account", "profile picture"],
    ),
    page(
        "sign_in",
        "Sign-in options",
        "ms-settings:signinoptions",
        &["sign in", "password", "pin", "windows hello"],
    ),
    page(
        "email_accounts",
        "Email and app accounts",
        "ms-settings:emailandaccounts",
        &["email", "accounts"],
    ),
    page(
        "other_users",
        "Family and other people",
        "ms-settings:otherusers",
        &["family", "other users", "add user"],
    ),
    page(
        "work_school",
        "Access work or school",
        "ms-settings:workplace",
        &["work", "school", "domain"],
    ),
    page(
        "sync",
        "Sync your settings",
        "ms-settings:sync",
        &["sync", "backup"],
    ),
    // Time and language
    page(
        "date_time",
        "Date and time settings",
        "ms-settings:dateandtime",
        &["date", "time", "time zone", "clock"],
    ),
    page(
        "region",
        "Region settings",
        "ms-settings:regionformatting",
        &["region", "formats", "country"],
    ),
    page(
        "language",
        "Language settings",
        "ms-settings:regionlanguage",
        &["language", "keyboard layout", "input language"],
    ),
    page(
        "speech",
        "Speech settings",
        "ms-settings:speech",
        &["speech", "voice"],
    ),
    // Gaming
    page(
        "game_bar",
        "Game bar settings",
        "ms-settings:gaming-gamebar",
        &["game bar", "xbox"],
    ),
    page(
        "game_mode",
        "Game Mode settings",
        "ms-settings:gaming-gamemode",
        &["game mode", "gaming"],
    ),
    page(
        "captures",
        "Captures settings",
        "ms-settings:gaming-gamedvr",
        &["game dvr", "captures"],
    ),
    // Accessibility
    page(
        "display_access",
        "Accessibility: Display",
        "ms-settings:easeofaccess-display",
        &["accessibility", "text size"],
    ),
    page(
        "magnifier",
        "Magnifier settings",
        "ms-settings:easeofaccess-magnifier",
        &["magnifier", "zoom"],
    ),
    page(
        "narrator",
        "Narrator settings",
        "ms-settings:easeofaccess-narrator",
        &["narrator", "screen reader"],
    ),
    page(
        "high_contrast",
        "High contrast settings",
        "ms-settings:easeofaccess-highcontrast",
        &["high contrast", "contrast themes"],
    ),
    page(
        "access_keyboard",
        "Accessibility: Keyboard",
        "ms-settings:easeofaccess-keyboard",
        &["sticky keys", "filter keys"],
    ),
    page(
        "access_mouse",
        "Accessibility: Mouse",
        "ms-settings:easeofaccess-mouse",
        &["mouse keys"],
    ),
    page(
        "pointer",
        "Mouse pointer and touch",
        "ms-settings:easeofaccess-mousepointer",
        &["pointer size", "cursor size"],
    ),
    page(
        "text_cursor",
        "Text cursor settings",
        "ms-settings:easeofaccess-cursor",
        &["text cursor", "caret"],
    ),
    page(
        "color_filters",
        "Color filters",
        "ms-settings:easeofaccess-colorfilter",
        &["color filters", "colour blind"],
    ),
    page(
        "captions",
        "Closed captions",
        "ms-settings:easeofaccess-closedcaptioning",
        &["captions", "subtitles"],
    ),
    page(
        "eye_control",
        "Eye control",
        "ms-settings:easeofaccess-eyecontrol",
        &["eye control"],
    ),
    page(
        "visual_effects",
        "Visual effects",
        "ms-settings:easeofaccess-visualeffects",
        &["animations", "transparency effects"],
    ),
    // Privacy
    page(
        "privacy",
        "Privacy settings",
        "ms-settings:privacy",
        &["privacy"],
    ),
    page(
        "location",
        "Location privacy",
        "ms-settings:privacy-location",
        &["location", "gps"],
    ),
    page(
        "camera_privacy",
        "Camera privacy",
        "ms-settings:privacy-webcam",
        &["camera access", "webcam access"],
    ),
    page(
        "microphone_privacy",
        "Microphone privacy",
        "ms-settings:privacy-microphone",
        &["microphone", "mic access"],
    ),
    page(
        "activity_history",
        "Activity history",
        "ms-settings:privacy-activityhistory",
        &["activity history", "timeline"],
    ),
    page(
        "diagnostics",
        "Diagnostics and feedback",
        "ms-settings:privacy-feedback",
        &["diagnostics", "telemetry", "feedback"],
    ),
    page(
        "file_system",
        "File system access",
        "ms-settings:privacy-broadfilesystemaccess",
        &["file system"],
    ),
    page(
        "notifications_privacy",
        "Notifications privacy",
        "ms-settings:privacy-notifications",
        &["notification access"],
    ),
    page(
        "voice_activation",
        "Voice activation",
        "ms-settings:privacy-voiceactivation",
        &["voice activation"],
    ),
    // Update and security
    page(
        "windows_update",
        "Windows Update",
        "ms-settings:windowsupdate",
        &["update", "updates", "check for updates"],
    ),
    page(
        "update_history",
        "Update history",
        "ms-settings:windowsupdate-history",
        &["update history", "installed updates"],
    ),
    page(
        "update_options",
        "Windows Update advanced options",
        "ms-settings:windowsupdate-options",
        &["update options"],
    ),
    page(
        "update_optional",
        "Optional updates",
        "ms-settings:windowsupdate-optionalupdates",
        &["optional updates", "driver updates"],
    ),
    page(
        "security",
        "Windows Security",
        "ms-settings:windowsdefender",
        &["defender", "antivirus", "firewall", "security"],
    ),
    page(
        "recovery",
        "Recovery settings",
        "ms-settings:recovery",
        &["recovery", "reset this pc", "advanced startup"],
    ),
    page(
        "activation",
        "Activation settings",
        "ms-settings:activation",
        &["activation", "product key", "licence"],
    ),
    page(
        "troubleshoot",
        "Troubleshoot settings",
        "ms-settings:troubleshoot",
        &["troubleshoot", "fix problems"],
    ),
    page(
        "developers",
        "For developers",
        "ms-settings:developers",
        &["developer mode", "developers"],
    ),
    page(
        "find_my_device",
        "Find my device",
        "ms-settings:findmydevice",
        &["find my device"],
    ),
    page(
        "delivery_optimization",
        "Delivery Optimization",
        "ms-settings:delivery-optimization",
        &["delivery optimisation"],
    ),
    page(
        "insider",
        "Windows Insider Program",
        "ms-settings:windowsinsider",
        &["insider"],
    ),
    page(
        "search",
        "Search settings",
        "ms-settings:search",
        &["search permissions", "searching windows"],
    ),
    page(
        "control_center",
        "Control center",
        "ms-settings:controlcenter",
        &["quick settings"],
    ),
];
