namespace Nook.Core.Security;

public enum PasswordStrengthLevel
{
    VeryWeak = 0,
    Weak = 1,
    Fair = 2,
    Strong = 3,
    VeryStrong = 4
}

public static class PasswordStrengthLevelExtensions
{
    public static string Label(this PasswordStrengthLevel level) => level switch
    {
        PasswordStrengthLevel.VeryWeak => "Very Weak",
        PasswordStrengthLevel.Weak => "Weak",
        PasswordStrengthLevel.Fair => "Fair",
        PasswordStrengthLevel.Strong => "Strong",
        PasswordStrengthLevel.VeryStrong => "Very Strong",
        _ => "Weak"
    };
}

public sealed record PasswordStrengthAssessment(
    PasswordStrengthLevel Level,
    double EntropyBits,
    string Feedback);

/// <summary>
/// Local character-diversity heuristic. Its score is not measured entropy and cannot
/// establish the randomness or predictability of a user-chosen password.
/// </summary>
public static class PasswordStrengthMeter
{
    private static readonly HashSet<string> CommonWeak = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "123456", "12345678", "qwerty", "letmein", "admin",
        "welcome", "monkey", "dragon", "baseball", "football", "passw0rd",
        "password1", "password123", "iloveyou", "trustno1", "sunshine", "master"
    };

    public static PasswordStrengthAssessment Evaluate(string? password)
    {
        var trimmed = (password ?? string.Empty).Trim('\r', '\n');
        if (trimmed.Length == 0)
        {
            return new PasswordStrengthAssessment(PasswordStrengthLevel.VeryWeak, 0, "Prefer a long, randomly generated passphrase.");
        }

        if (CommonWeak.Contains(trimmed))
        {
            return new PasswordStrengthAssessment(PasswordStrengthLevel.VeryWeak, 8, "Avoid commonly breached passwords.");
        }

        var hasLower = false;
        var hasUpper = false;
        var hasDigit = false;
        var hasSymbol = false;
        var unique = new HashSet<char>();
        foreach (var ch in trimmed)
        {
            unique.Add(ch);
            if (char.IsLower(ch)) hasLower = true;
            else if (char.IsUpper(ch)) hasUpper = true;
            else if (char.IsDigit(ch)) hasDigit = true;
            else hasSymbol = true;
        }

        var pool = 0;
        if (hasLower) pool += 26;
        if (hasUpper) pool += 26;
        if (hasDigit) pool += 10;
        if (hasSymbol) pool += 32;
        pool = Math.Max(pool, 10);

        var uniqueRatio = (double)unique.Count / trimmed.Length;
        var effectiveLen = trimmed.Length * Math.Min(1.0, uniqueRatio + 0.35);
        var bits = Math.Round(effectiveLen * Math.Log2(pool), 1);

        return bits switch
        {
            < 28 => new(PasswordStrengthLevel.VeryWeak, bits, "Prefer a long, randomly generated passphrase."),
            < 45 => new(PasswordStrengthLevel.Weak, bits, "Prefer a long, randomly generated passphrase."),
            < 64 => new(PasswordStrengthLevel.Fair, bits, "A character-based estimate cannot establish predictability."),
            < 85 => new(PasswordStrengthLevel.Strong, bits, "A character-based estimate cannot establish predictability."),
            _ => new(PasswordStrengthLevel.VeryStrong, bits, "A character-based estimate cannot establish predictability.")
        };
    }
}

/// <summary>
/// Progressive backoff limiter for repeated failed Master Password unlock attempts.
/// </summary>
public sealed class UnlockRateLimiter
{
    private readonly object _sync = new();
    private int _consecutiveFailures;
    private DateTimeOffset? _lockedUntil;

    public int FailureCount
    {
        get { lock (_sync) return _consecutiveFailures; }
    }

    public int RemainingCooldownSeconds(DateTimeOffset? now = null)
    {
        lock (_sync)
        {
            if (_lockedUntil is null) return 0;
            var delta = (_lockedUntil.Value - (now ?? DateTimeOffset.UtcNow)).TotalSeconds;
            if (delta <= 0)
            {
                _lockedUntil = null;
                return 0;
            }
            return (int)Math.Ceiling(delta);
        }
    }

    public int RecordFailure(DateTimeOffset? now = null)
    {
        lock (_sync)
        {
            _consecutiveFailures++;
            var cooldown = _consecutiveFailures switch
            {
                <= 2 => 0,
                3 => 2,
                4 => 5,
                5 => 15,
                6 => 30,
                _ => 60
            };
            if (cooldown > 0)
            {
                _lockedUntil = (now ?? DateTimeOffset.UtcNow).AddSeconds(cooldown);
            }
            return cooldown;
        }
    }

    public void RecordSuccess()
    {
        lock (_sync)
        {
            _consecutiveFailures = 0;
            _lockedUntil = null;
        }
    }
}
