namespace ClipperZero.Core;

[Flags]
public enum HotkeyModifiers
{
    // Values match the MOD_* flags of RegisterHotKey.
    None = 0,
    Alt = 1,
    Ctrl = 2,
    Shift = 4,
    Win = 8,
}

/// <param name="Key">A letter, a digit, or F1 to F24.</param>
public sealed record HotkeyGesture(HotkeyModifiers Modifiers, string Key)
{
    public static readonly HotkeyGesture Default = new(HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, "V");

    /// <summary>Win32 virtual key code.</summary>
    public uint VirtualKey => Key.Length == 1 ? Key[0] : 0x70u + uint.Parse(Key.AsSpan(1)) - 1;

    /// <summary>Keys as shown on key caps, in the usual Windows order.</summary>
    public IReadOnlyList<string> Parts
    {
        get
        {
            var parts = new List<string>();
            foreach (var modifier in new[] { HotkeyModifiers.Win, HotkeyModifiers.Ctrl, HotkeyModifiers.Alt, HotkeyModifiers.Shift })
            {
                if (Modifiers.HasFlag(modifier)) parts.Add(modifier.ToString());
            }
            parts.Add(Key);
            return parts;
        }
    }

    public override string ToString() => string.Join('+', Parts);

    /// <summary>Returns null for text that is not a usable global shortcut.</summary>
    public static HotkeyGesture? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = HotkeyModifiers.None;
        foreach (var part in parts[..^1])
        {
            if (!Enum.TryParse<HotkeyModifiers>(part, ignoreCase: true, out var modifier)
                || !Enum.IsDefined(modifier) || modifier == HotkeyModifiers.None)
            {
                return null;
            }
            modifiers |= modifier;
        }

        var key = parts[^1].ToUpperInvariant();
        var isCharacter = key.Length == 1 && (char.IsAsciiLetterUpper(key[0]) || char.IsAsciiDigit(key[0]));
        var isFunctionKey = key.Length is 2 or 3 && key[0] == 'F' && key[1] != '0'
            && int.TryParse(key.AsSpan(1), out var number) && number is >= 1 and <= 24;
        if (!isCharacter && !isFunctionKey) return null;

        // Shift+A or a bare letter would take that key away from every app.
        if (isCharacter && (modifiers & ~HotkeyModifiers.Shift) == 0) return null;

        return new HotkeyGesture(modifiers, key);
    }
}
