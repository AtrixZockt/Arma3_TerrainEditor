using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Data.Converters;
using Avalonia.Input;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What a key can be set for. The names are written to the settings.</summary>
public enum StudioKey
{
    Forward, Back, Left, Right, Up, Down, Faster,
    SwitchView, Focus, Whole, FullScreen,
    Terrain, Ground, Roads,
    /// <summary>The ten tools for objects; in the other modes the same keys pick that mode's tools, in their order.</summary>
    Tool1, Tool2, Tool3, Tool4, Tool5, Tool6, Tool7, Tool8, Tool9, Tool10,
    VerticalMode, SurfaceSnapping,
    Undo, Redo, Cut, Copy, Paste, Duplicate, Replace, SelectAll, Invert, Find,
    New, Open, Save, SaveAs, Check, Pack, Play,
}

/// <summary>
/// A key with the modifiers held to it. What is pressed blindly (flying, tools) counts by its place on the keyboard, so the same
/// keys fly on German and French ones; a shortcut such as Ctrl+Z counts by its letter.
/// </summary>
public readonly record struct KeyStroke(PhysicalKey Position, Key Letter, KeyModifiers Modifiers)
{
    public static KeyStroke At(PhysicalKey position) => new(position, Key.None, KeyModifiers.None);
    public static KeyStroke Of(Key letter, KeyModifiers modifiers = KeyModifiers.None) => new(PhysicalKey.None, letter, modifiers);

    public bool ByPosition => Position != PhysicalKey.None;
    public bool IsNone => Position == PhysicalKey.None && Letter == Key.None;

    /// <summary>The key itself, whatever is held with it.</summary>
    public bool IsKey(PhysicalKey position, Key letter) => ByPosition ? position == Position : letter == Letter && letter != Key.None;
    public bool Is(PhysicalKey position, Key letter, KeyModifiers modifiers) => IsKey(position, letter) && modifiers == Modifiers;

    /// <summary>As it is printed on this keyboard: "Ä", "Ctrl+Shift+S".</summary>
    public string Text => IsNone ? "" : Said(Modifiers) + (ByPosition ? KeyNames.Of(Position) : KeyNames.Of(Letter));

    private static string Said(KeyModifiers m) => (m.HasFlag(KeyModifiers.Control) ? Tr("Ctrl+") : "") + With(m & ~KeyModifiers.Control);
    private static string With(KeyModifiers m) =>
        (m.HasFlag(KeyModifiers.Control) ? "Ctrl+" : "") + (m.HasFlag(KeyModifiers.Alt) ? "Alt+" : "") + (m.HasFlag(KeyModifiers.Shift) ? "Shift+" : "");

    /// <summary>For the settings: "@W" is a place on the keyboard, "Ctrl+S" a letter.</summary>
    public string Stored => With(Modifiers) + (ByPosition ? "@" + Position : Letter.ToString());

    public static KeyStroke? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var parts = text.Split('+');
        var modifiers = KeyModifiers.None;
        foreach (var p in parts[..^1])
            switch (p)
            {
                case "Ctrl": modifiers |= KeyModifiers.Control; break;
                case "Alt": modifiers |= KeyModifiers.Alt; break;
                case "Shift": modifiers |= KeyModifiers.Shift; break;
                default: return null;
            }
        var name = parts[^1];
        if (name.StartsWith('@')) return Enum.TryParse<PhysicalKey>(name[1..], out var at) && Enum.IsDefined(at) && at != PhysicalKey.None ? new(at, Key.None, modifiers) : null;
        return Enum.TryParse<Key>(name, out var letter) && Enum.IsDefined(letter) && letter != Key.None ? new(PhysicalKey.None, letter, modifiers) : null;
    }
}

/// <summary>
/// Which key does what. It never changes: setting a key makes another map, so everything bound to the session's follows by itself.
/// The first four tools and flying are as in the Eden editor.
/// </summary>
public sealed class KeyMap
{
    private static readonly Dictionary<StudioKey, KeyStroke> First = new()
    {
        [StudioKey.Forward] = KeyStroke.At(PhysicalKey.W), [StudioKey.Back] = KeyStroke.At(PhysicalKey.S),
        [StudioKey.Left] = KeyStroke.At(PhysicalKey.A), [StudioKey.Right] = KeyStroke.At(PhysicalKey.D),
        [StudioKey.Up] = KeyStroke.At(PhysicalKey.Q), [StudioKey.Down] = KeyStroke.At(PhysicalKey.Z), [StudioKey.Faster] = KeyStroke.At(PhysicalKey.ShiftLeft),
        [StudioKey.SwitchView] = KeyStroke.Of(Key.M), [StudioKey.Focus] = KeyStroke.Of(Key.F), [StudioKey.Whole] = KeyStroke.Of(Key.Home), [StudioKey.FullScreen] = KeyStroke.Of(Key.F11),
        [StudioKey.Terrain] = KeyStroke.Of(Key.T), [StudioKey.Ground] = KeyStroke.Of(Key.G), [StudioKey.Roads] = KeyStroke.Of(Key.R),
        [StudioKey.Tool1] = KeyStroke.At(PhysicalKey.Digit1), [StudioKey.Tool2] = KeyStroke.At(PhysicalKey.Digit2),
        [StudioKey.Tool3] = KeyStroke.At(PhysicalKey.Digit3), [StudioKey.Tool4] = KeyStroke.At(PhysicalKey.Digit4),
        [StudioKey.Tool5] = KeyStroke.At(PhysicalKey.Digit5), [StudioKey.Tool6] = KeyStroke.At(PhysicalKey.Digit6),
        [StudioKey.Tool7] = KeyStroke.At(PhysicalKey.Digit7), [StudioKey.Tool8] = KeyStroke.At(PhysicalKey.Digit8),
        [StudioKey.Tool9] = KeyStroke.At(PhysicalKey.Digit9), [StudioKey.Tool10] = KeyStroke.At(PhysicalKey.Digit0),
        [StudioKey.VerticalMode] = KeyStroke.At(PhysicalKey.Quote), [StudioKey.SurfaceSnapping] = KeyStroke.At(PhysicalKey.Backslash),
        [StudioKey.Undo] = KeyStroke.Of(Key.Z, KeyModifiers.Control), [StudioKey.Redo] = KeyStroke.Of(Key.Y, KeyModifiers.Control),
        [StudioKey.Cut] = KeyStroke.Of(Key.X, KeyModifiers.Control), [StudioKey.SelectAll] = KeyStroke.Of(Key.A, KeyModifiers.Control),
        [StudioKey.Invert] = KeyStroke.Of(Key.I, KeyModifiers.Control), [StudioKey.Find] = KeyStroke.Of(Key.F, KeyModifiers.Control),
        [StudioKey.Copy] = KeyStroke.Of(Key.C, KeyModifiers.Control), [StudioKey.Paste] = KeyStroke.Of(Key.V, KeyModifiers.Control),
        [StudioKey.Duplicate] = KeyStroke.Of(Key.D, KeyModifiers.Control), [StudioKey.Replace] = KeyStroke.Of(Key.H, KeyModifiers.Control),
        [StudioKey.New] = KeyStroke.Of(Key.N, KeyModifiers.Control), [StudioKey.Open] = KeyStroke.Of(Key.O, KeyModifiers.Control),
        [StudioKey.Save] = KeyStroke.Of(Key.S, KeyModifiers.Control), [StudioKey.SaveAs] = KeyStroke.Of(Key.S, KeyModifiers.Control | KeyModifiers.Shift),
        [StudioKey.Check] = KeyStroke.Of(Key.F7), [StudioKey.Pack] = KeyStroke.Of(Key.F8), [StudioKey.Play] = KeyStroke.Of(Key.F5),
    };

    public static KeyMap Default { get; } = new();

    public static IReadOnlyList<StudioKey> All { get; } = Enum.GetValues<StudioKey>();

    private readonly Dictionary<StudioKey, KeyStroke> strokes = new(First);

    /// <param name="changed">The keys that differ from the first ones, as <see cref="Changed"/> gives them. What cannot be read is left out.</param>
    public KeyMap(IReadOnlyDictionary<string, string>? changed = null)
    {
        foreach (var (name, text) in changed ?? ReadOnlyDictionary<string, string>.Empty)
            if (Enum.TryParse<StudioKey>(name, out var key) && First.ContainsKey(key) && KeyStroke.Parse(text) is { } stroke && Refusal(key, stroke) is null) strokes[key] = stroke;
        Texts = strokes.ToDictionary(p => p.Key.ToString(), p => p.Value.Text);
        Gestures = strokes.Where(p => !p.Value.ByPosition).ToDictionary(p => p.Key.ToString(), p => new KeyGesture(p.Value.Letter, p.Value.Modifiers));
    }

    public KeyStroke this[StudioKey key] => strokes[key];
    public static KeyStroke FirstOf(StudioKey key) => First[key];

    /// <summary>What is printed on the keys, by the names of <see cref="StudioKey"/>; for bindings.</summary>
    public IReadOnlyDictionary<string, string> Texts { get; }

    /// <summary>The same for menu entries, of the keys that count by their letter.</summary>
    public IReadOnlyDictionary<string, KeyGesture> Gestures { get; }

    public string Text(StudioKey key) => strokes[key].Text;
    public string Text(params StudioKey[] keys) => string.Join(" ", keys.Select(Text));

    /// <summary>"W A S D"</summary>
    public string FlyText => Text(StudioKey.Forward, StudioKey.Left, StudioKey.Back, StudioKey.Right);
    public string UpDownText => Text(StudioKey.Up, StudioKey.Down);

    /// <summary>The key of the tool at this place (from 0) of a mode's palette.</summary>
    public string ToolText(int index) => Text(StudioKey.Tool1 + index);

    /// <summary>Those that differ from the first ones, for the settings.</summary>
    public Dictionary<string, string> Changed => strokes.Where(p => p.Value != First[p.Key]).ToDictionary(p => p.Key.ToString(), p => p.Value.Stored);

    public bool IsChanged(StudioKey key) => strokes[key] != First[key];

    public KeyMap With(StudioKey key, KeyStroke stroke) => new(new Dictionary<string, string>(Changed) { [key.ToString()] = stroke.Stored });

    /// <summary>Others that lie on the same key.</summary>
    public IEnumerable<StudioKey> Also(StudioKey key) => strokes.Where(p => p.Key != key && p.Value.Text == strokes[key].Text).Select(p => p.Key);

    // ---- What was pressed ----

    public bool Is(StudioKey key, KeyEventArgs e) => strokes[key].Is(e.PhysicalKey, e.Key, e.KeyModifiers);

    /// <summary>The key alone, for letting go of it.</summary>
    public bool IsKey(StudioKey key, KeyEventArgs e) => strokes[key].IsKey(e.PhysicalKey, e.Key);

    /// <summary>The place (from 0) in the palette of the tool this key picks, or -1.</summary>
    public int ToolIndex(KeyEventArgs e)
    {
        for (var k = StudioKey.Tool1; k <= StudioKey.Tool10; k++)
            if (Is(k, e)) return k - StudioKey.Tool1;
        return -1;
    }

    public static bool Flies(StudioKey key) => key <= StudioKey.Down;

    /// <summary>A key that moves the camera, the arrows left out.</summary>
    public bool IsFlyLetter(PhysicalKey position)
    {
        for (var k = StudioKey.Forward; k <= StudioKey.Down; k++)
            if (strokes[k].Position == position) return position != PhysicalKey.None;
        return false;
    }

    /// <summary>A key that moves the camera while the scene has the keyboard: one of those, or an arrow.</summary>
    public bool IsFlyKey(PhysicalKey position) => IsFlyLetter(position) || position is PhysicalKey.ArrowUp or PhysicalKey.ArrowDown or PhysicalKey.ArrowLeft or PhysicalKey.ArrowRight;

    /// <summary>Shift, unless another key was set to fly faster.</summary>
    public bool ShiftIsFaster => strokes[StudioKey.Faster].Position is PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight;

    /// <summary>
    /// Whether the scene takes this key even when a panel was clicked last. Not the arrows, Enter, Delete and so on: lists use them.
    /// </summary>
    public bool WorksAnywhere(KeyEventArgs e)
    {
        if (e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift
            && (IsFlyLetter(e.PhysicalKey) || IsKey(StudioKey.VerticalMode, e) || IsKey(StudioKey.SurfaceSnapping, e))) return true;
        return ToolIndex(e) >= 0 || Is(StudioKey.Focus, e) || Is(StudioKey.SwitchView, e) || Is(StudioKey.Terrain, e) || Is(StudioKey.Ground, e) || Is(StudioKey.Roads, e)
            || Is(StudioKey.Whole, e) && e.Key is not (Key.Home or Key.End or Key.PageUp or Key.PageDown);
    }

    // ---- Setting one ----

    /// <summary>Whether this one counts by its place on the keyboard.</summary>
    public static bool CountsByPosition(StudioKey key) => First[key].ByPosition;

    /// <summary>The stroke for a pressed key; null while only Ctrl, Alt or the Windows key is down.</summary>
    public static KeyStroke? FromPress(StudioKey key, PhysicalKey position, Key letter, KeyModifiers modifiers)
    {
        if (letter is Key.LeftShift or Key.RightShift) return key == StudioKey.Faster ? KeyStroke.At(PhysicalKey.ShiftLeft) : null;
        if (letter is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.None or Key.System or Key.DeadCharProcessed) return null;
        return CountsByPosition(key) && position != PhysicalKey.None ? new(position, Key.None, modifiers) : new(PhysicalKey.None, letter, modifiers);
    }

    /// <summary>Why a key cannot be set, or null.</summary>
    public static string? Refusal(StudioKey key, KeyStroke stroke)
    {
        if (stroke.Modifiers.HasFlag(KeyModifiers.Alt) || stroke.Modifiers.HasFlag(KeyModifiers.Meta)) return Tr("Alt opens the menus");
        if ((Flies(key) || key == StudioKey.Faster) && stroke.Modifiers != KeyModifiers.None) return Tr("A key that is held cannot have Ctrl or Shift");
        var name = stroke.ByPosition ? stroke.Position.ToString() : stroke.Letter.ToString();
        switch (name)
        {
            case "Enter" or "Return" or "Tab" or "Delete" or "Back" or "Backspace" or "Escape" or "NumPadEnter": return Tr($"{stroke.Text} is used by the tools and lists");
            case "ArrowUp" or "ArrowDown" or "ArrowLeft" or "ArrowRight" or "Up" or "Down" or "Left" or "Right": return Tr("The arrow keys always fly");
            case "BracketLeft" or "BracketRight": return Tr($"{stroke.Text} changes the size of the brush");
            case "F1": return Tr("F1 opens the manual");
            case "F2": return Tr("F2 renames");
        }
        return null;
    }
}

/// <summary>What is printed on the keys. It differs: ' \ and Z on an American keyboard are Ä # and Y on a German one, so Windows is asked.</summary>
public static class KeyNames
{
    /// <summary>The keys beside a menu entry.</summary>
    public static readonly IValueConverter OfGesture = new FuncValueConverter<KeyGesture?, string>(g => g is null ? "" : KeyStroke.Of(g.Key, g.KeyModifiers).Text);

    private static readonly Dictionary<PhysicalKey, int> ScanCodes = Codes();

    private static Dictionary<PhysicalKey, int> Codes()
    {
        var found = new Dictionary<PhysicalKey, int>();
        void Row(int first, params PhysicalKey[] keys) { for (int k = 0; k < keys.Length; k++) found[keys[k]] = first + k; }
        Row(0x02, PhysicalKey.Digit1, PhysicalKey.Digit2, PhysicalKey.Digit3, PhysicalKey.Digit4, PhysicalKey.Digit5, PhysicalKey.Digit6, PhysicalKey.Digit7, PhysicalKey.Digit8, PhysicalKey.Digit9, PhysicalKey.Digit0, PhysicalKey.Minus, PhysicalKey.Equal);
        Row(0x10, PhysicalKey.Q, PhysicalKey.W, PhysicalKey.E, PhysicalKey.R, PhysicalKey.T, PhysicalKey.Y, PhysicalKey.U, PhysicalKey.I, PhysicalKey.O, PhysicalKey.P, PhysicalKey.BracketLeft, PhysicalKey.BracketRight);
        Row(0x1E, PhysicalKey.A, PhysicalKey.S, PhysicalKey.D, PhysicalKey.F, PhysicalKey.G, PhysicalKey.H, PhysicalKey.J, PhysicalKey.K, PhysicalKey.L, PhysicalKey.Semicolon, PhysicalKey.Quote, PhysicalKey.Backquote);
        Row(0x2B, PhysicalKey.Backslash, PhysicalKey.Z, PhysicalKey.X, PhysicalKey.C, PhysicalKey.V, PhysicalKey.B, PhysicalKey.N, PhysicalKey.M, PhysicalKey.Comma, PhysicalKey.Period, PhysicalKey.Slash);
        Row(0x56, PhysicalKey.IntlBackslash);
        return found;
    }

    private static readonly Dictionary<PhysicalKey, string> Printed = new()
    {
        [PhysicalKey.Quote] = "'", [PhysicalKey.Backslash] = "\\", [PhysicalKey.Semicolon] = ";", [PhysicalKey.Backquote] = "`", [PhysicalKey.BracketLeft] = "[", [PhysicalKey.BracketRight] = "]",
        [PhysicalKey.Comma] = ",", [PhysicalKey.Period] = ".", [PhysicalKey.Slash] = "/", [PhysicalKey.Minus] = "-", [PhysicalKey.Equal] = "=", [PhysicalKey.IntlBackslash] = "<",
        [PhysicalKey.ShiftLeft] = "Shift", [PhysicalKey.ShiftRight] = "Shift", [PhysicalKey.CapsLock] = Tr("Caps Lock"), [PhysicalKey.PageUp] = Tr("Page up"), [PhysicalKey.PageDown] = Tr("Page down"),
    };

    private static readonly Dictionary<PhysicalKey, string> names = new();

    public static string Of(PhysicalKey key)
    {
        lock (names)
        {
            if (names.TryGetValue(key, out var known)) return known;
            var text = ScanCodes.TryGetValue(key, out int code) ? FromWindows(code) : null;
            return names[key] = text ?? (Printed.TryGetValue(key, out var printed) ? printed : Plain(key.ToString()));
        }
    }

    public static string Of(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        Key.PageUp => Tr("Page up"), Key.PageDown => Tr("Page down"), Key.CapsLock => Tr("Caps Lock"), Key.Home => Tr("Home||key"), Key.Delete => Tr("Del"), Key.Escape => "Esc",
        _ => VirtualKey(key) is { } code && OperatingSystem.IsWindows() && MapVirtualKey(code, 0) is > 0 and var scan ? FromWindows((int)scan) ?? Plain(key.ToString()) : Plain(key.ToString()),
    };

    /// <summary>"Digit5" is 5, "NumPad5" Num 5.</summary>
    private static string Plain(string name) => name.StartsWith("Digit", StringComparison.Ordinal) ? name[5..] : name.StartsWith("NumPad", StringComparison.Ordinal) ? "Num " + name[6..] : name;

    /// <summary>The keys whose letter depends on the keyboard, as Windows numbers them.</summary>
    private static uint? VirtualKey(Key key) => key switch
    {
        Key.OemSemicolon => 0xBA, Key.OemPlus => 0xBB, Key.OemComma => 0xBC, Key.OemMinus => 0xBD, Key.OemPeriod => 0xBE, Key.OemQuestion => 0xBF, Key.OemTilde => 0xC0,
        Key.OemOpenBrackets => 0xDB, Key.OemPipe => 0xDC, Key.OemCloseBrackets => 0xDD, Key.OemQuotes => 0xDE, Key.Oem8 => 0xDF, Key.OemBackslash => 0xE2,
        _ => null,
    };

    private static string? FromWindows(int scanCode)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var name = new StringBuilder(32);
        return GetKeyNameText(scanCode << 16, name, name.Capacity) > 0 ? name.ToString() : null;
    }

    [DllImport("user32.dll", EntryPoint = "GetKeyNameTextW", CharSet = CharSet.Unicode)]
    private static extern int GetKeyNameText(int param, StringBuilder name, int size);

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint code, uint how);
}
