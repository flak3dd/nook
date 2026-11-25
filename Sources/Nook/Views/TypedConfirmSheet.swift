import NookCore
import SwiftUI

/// A destructive-action confirmation sheet that requires the user to type an action word
/// (e.g. the number of notes about to be deleted) before the button enables.
struct TypedConfirmSheet: View {
    let title: String
    let message: String
    let requiredText: String
    let confirmLabel: String
    let palette: PastelPalette
    let onConfirm: () -> Void
    let onCancel: () -> Void

    @State private var typedText: String = ""
    @FocusState private var isFieldFocused: Bool

    private var isMatch: Bool {
        typedText.trimmingCharacters(in: .whitespaces) == requiredText
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(title)
                .font(.system(size: 14, weight: .semibold, design: .rounded))
                .foregroundStyle(Color(pastel: palette.primaryInk))

            Text(message)
                .font(.system(size: 11.5))
                .foregroundStyle(Color(pastel: palette.secondaryInk))
                .fixedSize(horizontal: false, vertical: true)

            Text("Type \(requiredText) to confirm")
                .font(.system(size: 11, weight: .medium, design: .monospaced))
                .foregroundStyle(Color(pastel: palette.secondaryInk))

            TextField("", text: $typedText)
                .textFieldStyle(.plain)
                .focused($isFieldFocused)
                .font(.system(size: 13, weight: .semibold, design: .monospaced))
                .foregroundStyle(Color(pastel: palette.primaryInk))
                .padding(.horizontal, 10)
                .padding(.vertical, 7)
                .background(
                    Color(pastel: palette.secretRowBackground),
                    in: RoundedRectangle(cornerRadius: 8, style: .continuous)
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .stroke(Color(pastel: palette.border), lineWidth: 1)
                )
                .onSubmit {
                    if isMatch {
                        onConfirm()
                    }
                }

            HStack(spacing: 8) {
                Spacer()

                Button("Cancel") { onCancel() }
                    .buttonStyle(.plain)
                    .font(.system(size: 11.5, weight: .medium))
                    .foregroundStyle(Color(pastel: palette.secondaryInk))
                    .padding(.horizontal, 11)
                    .padding(.vertical, 5)
                    .keyboardShortcut(.cancelAction)

                Button {
                    onConfirm()
                } label: {
                    Text(confirmLabel)
                        .font(.system(size: 11.5, weight: .semibold))
                        .foregroundStyle(Color.white)
                        .padding(.horizontal, 12)
                        .padding(.vertical, 5)
                        .background(
                            Color.red.opacity(isMatch ? 0.92 : 0.35),
                            in: Capsule()
                        )
                }
                .buttonStyle(.plain)
                .disabled(!isMatch)
                .keyboardShortcut(.defaultAction)
            }
        }
        .padding(18)
        .frame(width: 340)
        .background(Color(pastel: palette.idleCard))
        .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 14, style: .continuous)
                .stroke(Color(pastel: palette.border), lineWidth: 1)
        )
        .shadow(color: Color.black.opacity(0.22), radius: 22, y: 8)
        .onAppear { isFieldFocused = true }
    }
}