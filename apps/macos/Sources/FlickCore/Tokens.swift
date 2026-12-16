import Foundation

/// The theme-independent design tokens: `packages/tokens/scale.css`, as numbers. Nothing outside this file
/// holds a size, radius, spacing or duration literal. Colours come from the theme engine (`Theme/`).
public enum Tokens {
    /// Type sizes and line heights in points (`--l-fs-*`, `--l-lh-*`).
    public enum Typography {
        public static let micro: CGFloat = 11
        public static let caption: CGFloat = 12
        public static let captionLine: CGFloat = 16
        public static let body: CGFloat = 13
        public static let bodyLine: CGFloat = 20
        public static let input: CGFloat = 18
        public static let inputLine: CGFloat = 24
        public static let title: CGFloat = 20
        public static let titleLine: CGFloat = 26
    }

    /// Font families the app bundles (IBM Plex, OFL 1.1). `ui` is the chrome face, as `--l-ui`.
    public enum Family {
        public static let ui = "IBM Plex Mono"
        public static let prose = "IBM Plex Sans"
        public static let mono = "IBM Plex Mono"
    }

    /// Spacing scale `--l-sp-1` to `--l-sp-12`.
    public enum Space {
        public static let sp1: CGFloat = 2
        public static let sp2: CGFloat = 4
        public static let sp3: CGFloat = 6
        public static let sp4: CGFloat = 8
        public static let sp5: CGFloat = 10
        public static let sp6: CGFloat = 12
        public static let sp7: CGFloat = 14
        public static let sp8: CGFloat = 16
        public static let sp9: CGFloat = 20
        public static let sp10: CGFloat = 24
        public static let sp11: CGFloat = 32
        public static let sp12: CGFloat = 48
    }

    /// Corner radii: keycap, control, card and window.
    public enum Radius {
        public static let key: CGFloat = 4
        public static let control: CGFloat = 6
        public static let card: CGFloat = 10
        public static let window: CGFloat = 8
    }

    /// Sizes of the app chrome.
    public enum Size {
        public static let row: CGFloat = 34
        public static let input: CGFloat = 56
        public static let tab: CGFloat = 32
        public static let foot: CGFloat = 32
        public static let group: CGFloat = 28
        public static let panelWidth: CGFloat = 820
        public static let panelMaxHeight: CGFloat = 540
        public static let leftWidth: CGFloat = 360
        /// Label column of the detail pane facts, and the height of one detail action row (`.facts`, `.detail-act`).
        public static let factsColumn: CGFloat = 90
        public static let detailAction: CGFloat = 30
        /// Dash and gap length of the dashed rule above the detail actions.
        public static let dash: CGFloat = 3
        public static let menuWidth: CGFloat = 280
        public static let menuHeight: CGFloat = 187
        /// Tray menu status row and item row (`tray.css`: 38 + 12 + 4 x 32 + 9 = 187).
        public static let menuHead: CGFloat = 38
        public static let menuItem: CGFloat = 32
        /// Border width of every hairline.
        public static let hairline: CGFloat = 1
        /// The bar's top edge sits this fraction of the screen's height below the top.
        public static let barTopFraction: CGFloat = 0.18
        /// Height of the accent underline of the selected tab.
        public static let tabUnderline: CGFloat = 2
        /// More tabs than this and unselected tabs show their prefix only (`tabsCompact`).
        public static let tabsCompactAbove = 6
    }

    /// The snip overlay and its card (`apps/desktop/src/snip/snip.css`).
    public enum Snip {
        /// Card width (`--snip-card-w`).
        public static let cardWidth: CGFloat = 520
        /// AI card width, narrow-display threshold where Original and Result stack, and max thumbnail height.
        public static let aiCardWidth: CGFloat = cardWidth * 1.6
        public static let aiStackBelow: CGFloat = cardWidth * 1.3
        public static let thumbMaxHeight: CGFloat = 320
        /// Gap between the selection and its card.
        public static let cardGap: CGFloat = 8
        /// Opacity of the background tint while selecting, and behind a card (`--snip-scrim`).
        public static let scrim: CGFloat = 0.42
        public static let scrimCard: CGFloat = 0.22
        /// Width of the selection's accent outline, and of the loupe's middle-cell outline.
        public static let outline: CGFloat = 1.5
        public static let midOutline: CGFloat = 2
        /// Room a size label needs above the selection; closer to the top it moves inside.
        public static let labelRoom: CGFloat = 24
        /// Loupe: cells per side, cell size, box and its gap from the pointer.
        public static let loupeCells = 9
        public static let loupeCell: CGFloat = 16
        public static let loupeWidth: CGFloat = 160
        public static let loupeHeight: CGFloat = 184
        public static let loupeGap: CGFloat = 24
        /// Placeholder lines while a translation runs.
        public static let skeletonLines = 6
        /// Seconds a toast card stays up unless the pointer is on it, and a Copy button shows "Copied".
        public static let toast: TimeInterval = 1.5
        public static let copied: TimeInterval = 1.5
    }

    /// The first-run and tour window (`firstrun.css` `.fr-card`).
    public enum Onboarding {
        public static let windowWidth: CGFloat = 640
        public static let windowHeight: CGFloat = 440
    }

    /// The Settings window (`settings.css`, PLAN-settings fixed decisions 3 to 10).
    public enum Settings {
        /// Window size and its smallest size (`open_settings_window`).
        public static let windowWidth: CGFloat = 960
        public static let windowHeight: CGFloat = 640
        public static let minWidth: CGFloat = 760
        public static let minHeight: CGFloat = 520
        /// Sidebar width (`--l-nav-w`), sidebar icon size and the current item's accent pill.
        public static let navWidth: CGFloat = 232
        public static let navIcon: CGFloat = 18
        public static let pillWidth: CGFloat = 3
        public static let pillHeight: CGFloat = 16
        /// Brand mark in the sidebar head.
        public static let brandMark: CGFloat = 8
        /// Page header icon tile and its icon.
        public static let iconTile: CGFloat = 40
        public static let tileIcon: CGFloat = 22
        /// Controls (`--l-control-h`) and the widest text box.
        public static let controlHeight: CGFloat = 32
        public static let fieldWidth: CGFloat = 280
        /// Widest a description line runs before it wraps (`.sr-desc`, 60ch).
        public static let textWidth: CGFloat = 420
        /// Switch track and knob (`.sw`).
        public static let switchWidth: CGFloat = 40
        public static let switchHeight: CGFloat = 22
        public static let switchKnob: CGFloat = 14
        /// Width of the Add key dialog.
        public static let dialogWidth: CGFloat = 460
    }

    /// Motion durations in seconds: press, reveal and scene (`--l-dur-*`).
    public enum Motion {
        public static let press: TimeInterval = 0.120
        public static let reveal: TimeInterval = 0.220
        public static let scene: TimeInterval = 0.320
        /// The bar's show animation starts this far above its rest position and this transparent.
        public static let showOffset: CGFloat = 6
        public static let showAlpha: CGFloat = 0.85

        /// A duration, or zero when the system asks for reduced motion.
        public static func duration(_ seconds: TimeInterval, reduceMotion: Bool) -> TimeInterval {
            reduceMotion ? 0 : seconds
        }
    }

    /// True when more tabs are shown than fit the bar, so unselected tabs shorten to their prefix.
    public static func tabsCompact(count: Int) -> Bool {
        count > Size.tabsCompactAbove
    }
}
