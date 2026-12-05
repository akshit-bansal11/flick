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
