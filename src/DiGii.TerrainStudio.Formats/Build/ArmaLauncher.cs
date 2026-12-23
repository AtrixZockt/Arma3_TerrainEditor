using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace DiGii.TerrainStudio.Formats.Build;

public enum PlayStart { OnFoot, Eden }
public enum PlayWeather { Clear, Cloudy, Rain, Fog }

/// <param name="World">The terrain's class in CfgWorlds.</param>
/// <param name="X">Metres east; <paramref name="Z"/> north, <paramref name="Height"/> above the sea.</param>
/// <param name="Heading">Degrees, 0 is north.</param>
/// <param name="Mods">Their folders, the terrain's own first.</param>
public sealed record PlayJob(string World, PlayStart Start, float X, float Z, float Ground, float Height, float Heading, float Pitch,
    DateOnly Date, TimeOnly Time, PlayWeather Weather, bool Windowed, IReadOnlyList<string> Mods);

/// <summary>Starts the game on a terrain where the editor's camera is.</summary>
public static class ArmaLauncher
{
    private static string F(FormattableString text) => FormattableString.Invariant(text);

    private static (double Clouds, double Rain, double Fog) Sky(PlayWeather w) => w switch
    {
        PlayWeather.Cloudy => (0.6, 0, 0),
        PlayWeather.Rain => (0.9, 0.7, 0.05),
        PlayWeather.Fog => (0.5, 0, 0.35),
        _ => (0, 0, 0),
    };

    /// <summary>Everything after arma3_x64.exe.</summary>
    /// <param name="mission">The mission.sqm the Eden editor opens; only used for that.</param>
    internal static IReadOnlyList<string> Arguments(PlayJob job, string mission)
    {
        var all = new List<string> { "-skipIntro", "-noSplash", "-world=empty", "-mod=" + string.Join(';', job.Mods) };
        if (job.Windowed) all.Add("-window");
        // The command line takes no double quotes inside a parameter: only single ones in the script.
        all.Add(job.Start == PlayStart.Eden ? mission : $"-init=playScriptedMission ['{job.World}',{{{Script(job)}}},missionConfigFile,true]");
        return all;
    }

    /// <summary>A soldier on the ground below the camera, looking where it looks.</summary>
    internal static string Script(PlayJob job)
    {
        var (clouds, rain, fog) = Sky(job.Weather);
        return F($"private _u=(createGroup west) createUnit ['B_Soldier_F',[{job.X:0.##},{job.Z:0.##},0],[],0,'CAN_COLLIDE'];_u setDir {job.Heading:0.#};selectPlayer _u;")
            + F($"setDate [{job.Date.Year},{job.Date.Month},{job.Date.Day},{job.Time.Hour},{job.Time.Minute}];0 setOvercast {clouds};0 setRain {rain};0 setFog {fog};forceWeatherChange;");
    }

    /// <summary>A mission with one soldier; the Eden editor opens with its camera where the editor's is.</summary>
    internal static string Mission(PlayJob job)
    {
        var (clouds, rain, fog) = Sky(job.Weather);
        double yaw = job.Heading * Math.PI / 180, pitch = job.Pitch * Math.PI / 180;
        double x = Math.Sin(yaw), z = Math.Cos(yaw), flat = Math.Cos(pitch), rise = Math.Sin(pitch);
        return $$"""
            version=54;
            class EditorData
            {
            	moveGridStep=1;
            	angleGridStep=0.2617994;
            	scaleGridStep=1;
            	autoGroupingDist=10;
            	toggles=1;
            	class ItemIDProvider
            	{
            		nextID=2;
            	};
            	class Camera
            	{
            		pos[]={ {{F($"{job.X:0.###},{job.Height:0.###},{job.Z:0.###}")}} };
            		dir[]={ {{F($"{x * flat:0.######},{rise:0.######},{z * flat:0.######}")}} };
            		up[]={ {{F($"{-x * rise:0.######},{flat:0.######},{-z * rise:0.######}")}} };
            		aside[]={ {{F($"{z:0.######},0,{-x:0.######}")}} };
            	};
            };
            binarizationWanted=0;
            sourceName="DTS_Test";
            addons[]=
            {
            	"A3_Characters_F"
            };
            randomSeed=1;
            class Mission
            {
            	class Intel
            	{
            		timeOfChanges=1800.0002;
            		startWeather={{F($"{clouds}")}};
            		forecastWeather={{F($"{clouds}")}};
            		startRain={{F($"{rain}")}};
            		forecastRain={{F($"{rain}")}};
            		startFog={{F($"{fog}")}};
            		forecastFog={{F($"{fog}")}};
            		year={{job.Date.Year}};
            		month={{job.Date.Month}};
            		day={{job.Date.Day}};
            		hour={{job.Time.Hour}};
            		minute={{job.Time.Minute}};
            	};
            	class Entities
            	{
            		items=1;
            		class Item0
            		{
            			dataType="Group";
            			side="West";
            			class Entities
            			{
            				items=1;
            				class Item0
            				{
            					dataType="Object";
            					class PositionInfo
            					{
            						position[]={ {{F($"{job.X:0.###},{job.Ground:0.###},{job.Z:0.###}")}} };
            						angles[]={ {{F($"0,{yaw:0.######},0")}} };
            					};
            					side="West";
            					flags=7;
            					class Attributes
            					{
            						isPlayer=1;
            					};
            					id=1;
            					type="B_Soldier_F";
            				};
            			};
            			class Attributes
            			{
            			};
            			id=0;
            		};
            	};
            };

            """;
    }

    /// <summary>Starts the game and waits a moment, for one that is gone again at once did not start.</summary>
    /// <param name="work">The editor's own folder, for the mission Eden opens.</param>
    /// <returns>Null when it runs; else what went wrong.</returns>
    public static async Task<string?> StartAsync(BuildTools tools, PlayJob job, string work, Action<string> line, CancellationToken stop, int patience = 6000)
    {
        if (tools.Game is not { } game) return "Arma 3 was not found on this computer.";
        var mission = Path.Combine(work, "play", $"DTS_Test.{job.World}", "mission.sqm");
        if (job.Start == PlayStart.Eden)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(mission)!);
            await File.WriteAllTextAsync(mission, Mission(job).ReplaceLineEndings("\r\n"), new UTF8Encoding(false), stop);
        }
        var start = new ProcessStartInfo(game) { WorkingDirectory = Path.GetDirectoryName(game), UseShellExecute = false };
        foreach (var a in Arguments(job, mission)) start.ArgumentList.Add(a);
        line($"\"{game}\" " + string.Join(' ', start.ArgumentList.Select(a => a.Contains(' ') || a.Contains(';') ? $"\"{a}\"" : a)));
        try
        {
            using var p = Process.Start(start);
            if (p is null) return "Windows did not start it.";
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
            wait.CancelAfter(patience);
            try { await p.WaitForExitAsync(wait.Token); }
            catch (OperationCanceledException) { return null; } // it runs
            // Steam may have started it anew under itself.
            await Task.Delay(patience / 3, CancellationToken.None);
            return tools.IsGameRunning() ? null : string.Create(CultureInfo.InvariantCulture, $"It ended again at once (code {p.ExitCode}). Is Steam running?");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return e.Message; }
    }
}
