import AppKit

let app = NSApplication.shared
let delegate = NookAppDelegate()
app.delegate = delegate
withExtendedLifetime(delegate) {
    app.run()
}
