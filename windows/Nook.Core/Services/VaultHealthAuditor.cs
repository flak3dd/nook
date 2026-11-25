using Nook.Core.Models;
using Nook.Core.Security;

namespace Nook.Core.Services;

public enum VaultHealthSeverity
{
    Critical,
    Warning,
    Info
}

public enum VaultHealthFindingKind
{
    ExpiredSecret,
    ExpiringSoon,
    ReusedSecret,
    WeakSecret,
    Missing2FA,
    LegacyKdf
}

public sealed record VaultHealthFinding(
    string Id,
    VaultHealthSeverity Severity,
    VaultHealthFindingKind Kind,
    Guid? NoteId,
    string NoteTitle,
    string? SecretLabel,
    string Message);

public sealed record VaultHealthReport(
    int Score,
    int TotalNotes,
    int TotalSecrets,
    int ExpiredCount,
    int ExpiringSoonCount,
    int UrgentExpiry7DaysCount,
    int ReusedCount,
    int WeakCount,
    int LoginsWithout2FACount,
    string KdfSummary,
    bool KeyfileEnabled,
    List<VaultHealthFinding> Findings);

/// <summary>
/// Aggregates vault-wide security hygiene: expired/expiring tokens, reused secrets, weak passwords,
/// logins missing 2FA, and KDF/keyfile posture.
/// </summary>
public static class VaultHealthAuditor
{
    public static VaultHealthReport Audit(
        IReadOnlyList<NoteItem> notes,
        VaultEnvelopeHeader? header = null,
        DateTimeOffset? now = null)
    {
        var current = now ?? DateTimeOffset.UtcNow;
        var activeNotes = notes.Where(n => !n.IsTrashed).ToList();
        var reusedIds = VaultHygiene.ReusedSecretIds(activeNotes);
        var findings = new List<VaultHealthFinding>();

        var totalSecrets = 0;
        var expiredCount = 0;
        var expiringSoonCount = 0;
        var urgent7dCount = 0;
        var reusedCount = 0;
        var weakCount = 0;
        var loginsWithout2FA = 0;

        foreach (var note in activeNotes)
        {
            var noteTitle = string.IsNullOrWhiteSpace(note.Title) ? "Untitled Note" : note.Title;
            var hasTotp = note.Secrets.Any(s => TotpGenerator.ConfigurationFor(s) is not null);

            if (note.Category == NoteCategory.Login && !hasTotp && note.Secrets.Count > 0)
            {
                loginsWithout2FA++;
                findings.Add(new VaultHealthFinding(
                    $"no2fa-{note.Id}",
                    VaultHealthSeverity.Info,
                    VaultHealthFindingKind.Missing2FA,
                    note.Id,
                    noteTitle,
                    null,
                    $"Login card '{noteTitle}' has no 2FA (TOTP) seed configured."));
            }

            foreach (var entry in note.Secrets)
            {
                totalSecrets++;
                var label = string.IsNullOrWhiteSpace(entry.Label) ? "Secret" : entry.Label;

                if (entry.GetExpiryState(current) is { } state)
                {
                    if (state.Kind == SecretExpiryKind.Expired)
                    {
                        expiredCount++;
                        urgent7dCount++;
                        findings.Add(new VaultHealthFinding(
                            $"exp-{entry.Id}",
                            VaultHealthSeverity.Critical,
                            VaultHealthFindingKind.ExpiredSecret,
                            note.Id,
                            noteTitle,
                            label,
                            $"{label} expired {(state.Days <= 0 ? "today" : $"{state.Days}d ago")} — rotate immediately."));
                    }
                    else if (state.Kind == SecretExpiryKind.ExpiringSoon)
                    {
                        expiringSoonCount++;
                        if (state.Days <= 7) urgent7dCount++;
                        findings.Add(new VaultHealthFinding(
                            $"soon-{entry.Id}",
                            VaultHealthSeverity.Warning,
                            VaultHealthFindingKind.ExpiringSoon,
                            note.Id,
                            noteTitle,
                            label,
                            $"{label} expires in {state.Days}d."));
                    }
                }

                if (reusedIds.Contains(entry.Id))
                {
                    reusedCount++;
                    findings.Add(new VaultHealthFinding(
                        $"reused-{entry.Id}",
                        VaultHealthSeverity.Warning,
                        VaultHealthFindingKind.ReusedSecret,
                        note.Id,
                        noteTitle,
                        label,
                        $"{label} is reused across multiple notes."));
                }

                var trimmedVal = entry.Value.Trim();
                if (entry.IsMaskedByDefault && trimmedVal.Length > 0 && TotpGenerator.ConfigurationFor(entry) is null)
                {
                    var assessment = PasswordStrengthMeter.Evaluate(trimmedVal);
                    if (trimmedVal.Length < 10 || assessment.EntropyBits < 36)
                    {
                        weakCount++;
                        findings.Add(new VaultHealthFinding(
                            $"weak-{entry.Id}",
                            VaultHealthSeverity.Warning,
                            VaultHealthFindingKind.WeakSecret,
                            note.Id,
                            noteTitle,
                            label,
                            $"{label} may be weak ({trimmedVal.Length} characters; based on a limited character-diversity heuristic)."));
                    }
                }
            }
        }

        var penalty = expiredCount * 16 + expiringSoonCount * 5 + reusedCount * 8 + weakCount * 7 + Math.Min(loginsWithout2FA, 4) * 2;
        string kdfSummary;
        var keyfileEnabled = header?.IsKeyfileRequired == true;
        if (header is not null)
        {
            if (header.Protection == VaultProtectionMode.Passphrase)
            {
                if (header.EffectiveKdf == VaultKdfAlgorithm.Argon2id)
                {
                    kdfSummary = $"NOOKv3 Argon2id ({header.MemoryKiB ?? VaultCrypto.DefaultArgon2MemoryKiB} KiB, t={header.TimeCost ?? VaultCrypto.DefaultArgon2TimeCost})";
                }
                else
                {
                    kdfSummary = $"NOOKv2 PBKDF2-SHA256 ({header.Iterations ?? VaultCrypto.DefaultPbkdf2Iterations} rounds)";
                    penalty += 5;
                    findings.Add(new VaultHealthFinding(
                        "legacy-kdf",
                        VaultHealthSeverity.Info,
                        VaultHealthFindingKind.LegacyKdf,
                        null,
                        "Vault Encryption",
                        null,
                        "Update Master Password in Preferences to upgrade to memory-hard NOOKv3 Argon2id."));
                }
            }
            else
            {
                kdfSummary = "Windows DPAPI / Device Keychain (AES-256-GCM)";
            }
        }
        else
        {
            kdfSummary = "AES-256-GCM";
        }

        findings.Sort((a, b) =>
        {
            var sevCmp = a.Severity.CompareTo(b.Severity);
            return sevCmp != 0 ? sevCmp : string.Compare(a.NoteTitle, b.NoteTitle, StringComparison.OrdinalIgnoreCase);
        });

        var score = Math.Clamp(100 - penalty, 0, 100);
        return new VaultHealthReport(
            score,
            activeNotes.Count,
            totalSecrets,
            expiredCount,
            expiringSoonCount,
            urgent7dCount,
            reusedCount,
            weakCount,
            loginsWithout2FA,
            kdfSummary,
            keyfileEnabled,
            findings);
    }
}
