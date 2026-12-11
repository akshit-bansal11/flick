import AppKit
import FlickCore

/// The add-key sheet (ADR-011, `AddKeyDialog.tsx`): a secure box, the risk warning and a confirmation box that
/// gates Save. The value goes to the vault once and the box is cleared; nothing ever reads a key back.
@MainActor
final class AddKeyDialog: NSObject, NSTextFieldDelegate {
    private let name: SecretName
    private let model: SettingsModel
    private let sheet: NSWindow
    private let box = NSSecureTextField()
    private let acknowledge: NSButton
    private let save: NSButton
    private let failure: NSTextField
    private var busy = false
    /// Keeps the dialog alive while its sheet is up.
    private static var current: AddKeyDialog?

    /// Opens the sheet on `window` for the secret `name`, described as `title` (a provider or integration).
    static func open(
        on window: NSWindow, name: SecretName, title: String, replace: Bool, model: SettingsModel, palette: Palette
    ) {
        let dialog = AddKeyDialog(name: name, title: title, replace: replace, model: model, palette: palette)
        current = dialog
        window.beginSheet(dialog.sheet)
        dialog.sheet.makeFirstResponder(dialog.box)
    }

    private init(name: SecretName, title: String, replace: Bool, model: SettingsModel, palette: Palette) {
        self.name = name
        self.model = model
        let kit = SettingsKit(palette: palette)
        sheet = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: Tokens.Settings.dialogWidth, height: 0), styleMask: [.titled],
            backing: .buffered, defer: false)
        acknowledge = NSButton(checkboxWithTitle: KeyDialog.acknowledgement, target: nil, action: nil)
        save = NSButton(title: "Save", target: nil, action: nil)
        failure = kit.error("")
        super.init()
        box.placeholderString = "Paste the key"
        box.setAccessibilityLabel(KeyDialog.title(replace: replace, name: title))
        box.delegate = self
        box.translatesAutoresizingMaskIntoConstraints = false
        let width = Tokens.Settings.dialogWidth - 2 * Tokens.Space.sp9
        box.widthAnchor.constraint(equalToConstant: width).isActive = true
        acknowledge.target = self
        acknowledge.action = #selector(update)
        save.target = self
        save.action = #selector(commit)
        save.keyEquivalent = "\r"
        let cancel = NSButton(title: "Cancel", target: self, action: #selector(dismiss))
        cancel.keyEquivalent = "\u{1b}"
        failure.isHidden = true
        let host = name.host
        let heading = KeyDialog.title(replace: replace, name: title)
        let stack = kit.vstack(
            [
                kit.text(heading, size: Tokens.Typography.title, weight: .semibold),
                kit.text(KeyDialog.keyHelp(host: host), color: palette.muted, wraps: true),
                box,
                kit.text(KeyDialog.warning(host: host), wraps: true),
                acknowledge,
                failure,
                kit.hstack([cancel, save]),
            ], spacing: Tokens.Space.sp6)
        stack.edgeInsets = NSEdgeInsets(
            top: Tokens.Space.sp9, left: Tokens.Space.sp9, bottom: Tokens.Space.sp9, right: Tokens.Space.sp9)
        let root = FillView(fill: palette.panel)
        stack.translatesAutoresizingMaskIntoConstraints = false
        root.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.topAnchor.constraint(equalTo: root.topAnchor),
            stack.bottomAnchor.constraint(equalTo: root.bottomAnchor),
            stack.leadingAnchor.constraint(equalTo: root.leadingAnchor),
            stack.trailingAnchor.constraint(equalTo: root.trailingAnchor),
        ])
        sheet.contentView = root
        update()
    }

    func controlTextDidChange(_ obj: Notification) {
        update()
    }

    @objc private func update() {
        save.isEnabled = KeyDialog.canSave(value: box.stringValue, acknowledged: acknowledge.state == .on, busy: busy)
    }

    @objc private func commit() {
        guard save.isEnabled else { return }
        let value = SecretString(box.stringValue)
        box.stringValue = ""
        busy = true
        update()
        let acknowledged = acknowledge.state == .on
        Task { [weak self] in
            guard let self else { return }
            let why = await self.model.saveSecret(value, as: self.name, acknowledged: acknowledged)
            self.busy = false
            if let why {
                self.failure.stringValue = why
                self.failure.isHidden = false
                self.update()
            } else {
                self.dismiss()
            }
        }
    }

    @objc private func dismiss() {
        box.stringValue = ""
        sheet.sheetParent?.endSheet(sheet)
        AddKeyDialog.current = nil
    }
}
