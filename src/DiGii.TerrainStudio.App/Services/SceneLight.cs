using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>
/// The light in the scene: always the same, or that of a time of day, with the sun where it stands on the terrain's place on the
/// globe. Nothing of it is kept: a terrain opens in the usual light. Only <see cref="StartHereCommand"/> changes the terrain.
/// </summary>
public sealed partial class SceneLight : ObservableObject
{
    private readonly EditorSession session;
    private double latitude = BaseMap.All[0].Latitude;
    private DateOnly startDay = new(2035, 6, 24), day = new(2035, 6, 24);
    private TimeOnly start = new(12, 0);

    internal SceneLight(EditorSession session)
    {
        this.session = session;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorSession.Terrain)) Reset();
            else if (e.PropertyName == nameof(EditorSession.GameSettings) && (IsOpen || IsOwn)) Read();
        };
    }

    /// <summary>The panel over the scene is there.</summary>
    [ObservableProperty] private bool isOpen;

    /// <summary>The light is that of <see cref="Hour"/>.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsUsual), nameof(Tip))] private bool isOwn;

    /// <summary>The time of day, 0 to 24, in steps of a quarter of an hour.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TimeText), nameof(Tip), nameof(IsMorning), nameof(IsNoon), nameof(IsEvening), nameof(IsNight), nameof(StartButton), nameof(StartTip), nameof(CanStart))]
    private double hour = 12;

    public bool IsUsual => !IsOwn;
    public string Tip => IsOwn ? Tr($"Light: {TimeText}") : Tr("Light: always the same");

    partial void OnIsOpenChanged(bool value) { if (value) Read(); }
    partial void OnIsOwnChanged(bool value)
    {
        if (value) Read();
        Apply();
    }
    partial void OnHourChanged(double value) => Apply();

    [RelayCommand] private void Usual() => IsOwn = false;
    [RelayCommand] private void Own() => IsOwn = true;

    // ---- The time ----

    private const double Morning = 6, Noon = 12, Evening = 18, Night = 22.5;

    [RelayCommand]
    private void Go(string when) => Hour = when switch { "morning" => Morning, "evening" => Evening, "night" => Night, _ => Noon };

    public bool IsMorning => Hour == Morning;
    public bool IsNoon => Hour == Noon;
    public bool IsEvening => Hour == Evening;
    public bool IsNight => Hour == Night;

    private TimeOnly Time => new TimeOnly(0, 0).Add(TimeSpan.FromMinutes(Math.Round(Hour * 60)));
    public string TimeText => Text(Time);
    private static string Text(TimeOnly t) => t.ToString("HH:mm", CultureInfo.InvariantCulture);

    // ---- The day and the place ----

    public double Latitude => latitude;
    public int DayOfYear => day.DayOfYear;

    private static readonly string[] DayForms = ["d/M", "d.M", "d.M.", "d/M/yyyy", "d.M.yyyy", "yyyy-M-d", Tr("d MMMM"), Tr("d MMM"), Tr("d MMMM yyyy"), "d MMMM", "MMMM d"];
    public string DayText
    {
        get => day.ToString(Tr("d MMMM"), Texts.Culture);
        set
        {
            // 29 February is no day of every year, and a day without one would be read as of this year.
            if (DateTime.TryParseExact(value.Trim(), DayForms, Texts.Culture, DateTimeStyles.None, out var d) && d.Day <= DateTime.DaysInMonth(startDay.Year, d.Month)) day = new(startDay.Year, d.Month, d.Day);
            RaiseDay();
            Apply();
        }
    }

    public string PlaceText => Tr($"at {Math.Abs(latitude).ToString("0.0", CultureInfo.InvariantCulture)}° {(latitude < 0 ? "S" : "N")}");

    public string SunText => DayLight.SunTimes(latitude, day.DayOfYear) switch
    {
        ({ } up, { } down) => Tr($"Sun up {Clock(up)} to {Clock(down)}"),
        _ => DayLight.SunAt(12, latitude, day.DayOfYear).Y > 0 ? Tr("The sun does not set") : Tr("The sun does not rise"),
    };
    private static string Clock(double h) => Text(new TimeOnly(0, 0).Add(TimeSpan.FromMinutes(Math.Round(h * 60))));

    // ---- When missions start ----

    /// <summary>config.cpp was written by hand: the program does not change it.</summary>
    public bool IsInOwnConfig { get; private set; }

    public string StartText => Tr($"Missions start at {Text(start)}");
    public bool CanStart => session.Terrain is not null && (Time != start || day != startDay);
    public string StartButton => IsInOwnConfig ? Tr("Copy the lines") : Tr($"Start at {TimeText}");
    public string StartTip => IsInOwnConfig
        ? Tr($"You wrote config.cpp yourself. This copies the lines for {DayText} at {TimeText}, to paste into it.")
        : Tr($"Missions on this terrain start on {DayText} at {TimeText}, unless they say something else");

    [RelayCommand]
    private async Task StartHere()
    {
        if (!CanStart) return;
        string date = day.ToString("d/M/yyyy", CultureInfo.InvariantCulture);
        if (IsInOwnConfig)
        {
            if (session.Dialogs is not { } d) return;
            await d.CopyTextAsync($"{Tr("// Into the class of the terrain in CfgWorlds, in place of the lines with the same names:")}\r\nstartDate = \"{date}\";\r\nstartTime = \"{TimeText}\";\r\n");
            session.Info(Tr("Copied the lines for the start of missions."));
            return;
        }
        session.SetGameSettings(session.GameSettings with { StartDate = date, StartTime = TimeText });
        session.Info(Tr($"Missions on this terrain start on {DayText} at {TimeText}."));
    }

    // ---- ----

    private void Reset()
    {
        IsOwn = false;
        Hour = Noon;
        day = startDay;
        if (IsOpen) Read();
    }

    /// <summary>Takes place and start from config.cpp or the terrain's settings. A day set by hand stays.</summary>
    private void Read()
    {
        var own = session.AddonFolder is { } folder && File.Exists(Path.Combine(folder, Formats.Build.GameFiles.Config)) && !session.Written.IsOurs(Path.Combine(folder, Formats.Build.GameFiles.Config)) ? session.ReadOwnConfig() : null;
        var settings = session.GameSettings;
        var from = BaseMap.Of(own?.Base ?? settings.Base);
        bool untouched = day == startDay;
        IsInOwnConfig = own is not null;
        latitude = own is null ? settings.Latitude : own.Latitude ?? from.Latitude;
        if (DateOnly.TryParseExact(own is null ? settings.StartDate : own.StartDate ?? from.StartDate, "d/M/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) startDay = d;
        if (BuildSettings.Read(own is null ? settings.StartTime : own.StartTime ?? from.StartTime) is { } t) start = t;
        if (untouched) day = startDay;
        RaiseDay();
        foreach (var name in new[] { nameof(Latitude), nameof(PlaceText), nameof(IsInOwnConfig), nameof(StartText) }) OnPropertyChanged(name);
        Apply();
    }

    private void RaiseDay()
    {
        foreach (var name in new[] { nameof(DayText), nameof(DayOfYear), nameof(SunText), nameof(CanStart), nameof(StartButton), nameof(StartTip) }) OnPropertyChanged(name);
    }

    private void Apply() => session.SetLight(IsOwn ? DayLight.At(Hour, latitude, day.DayOfYear) : DayLight.Usual);
}
