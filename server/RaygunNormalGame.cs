using System.Text.Json;
using System.Text.Json.Serialization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;
using Path = System.IO.Path;

namespace RaygunServer;

/// <summary>
/// Each player's choice: the Ray Gun in their normal gameplay (the hideout's chalk wall and ammo box), or only in the
/// Kennerz Zombies mode. Kept per profile in normalgame.json next to the DLL; a player who hasn't picked yet plays as
/// before (on), and every client asks them (the Kennerz mods' shared first-launch question, or F12). A choice counts
/// from the next server start. Switched off, the Ray Guns and cells that player owns are removed at every server start (their side
/// file into removed/, overwritten each time; the profile file itself never holds them).
/// </summary>
internal static class RaygunNormalGame
{
    private static string ModDir => Path.GetDirectoryName(typeof(RaygunNormalGame).Assembly.Location)!;
    private static string FilePath => Path.Combine(ModDir, "normalgame.json");

    private static readonly object Lock = new();
    private static Dictionary<string, bool>? _saved, _atStart;

    private static Dictionary<string, bool> Saved
    {
        get
        {
            if (_saved != null)
                return _saved;
            try
            {
                _saved = File.Exists(FilePath) ? JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(FilePath)) ?? new() : new();
            }
            catch
            {
                _saved = new();
            }
            return _saved;
        }
    }

    private static Dictionary<string, bool> AtStart
    {
        get
        {
            lock (Lock)
                return _atStart ??= new Dictionary<string, bool>(Saved);
        }
    }

    /// <summary>On for this player since the server started (not picked yet: on, as before).</summary>
    public static bool Now(string? profileId) => profileId == null || !AtStart.TryGetValue(profileId, out bool on) || on;

    /// <summary>The player's saved pick (from the next start), or null if they haven't picked.</summary>
    public static bool? Next(string profileId)
    {
        lock (Lock)
            return Saved.TryGetValue(profileId, out bool on) ? on : null;
    }

    public static void Set(string profileId, bool on)
    {
        lock (Lock)
        {
            _ = AtStart;
            Saved[profileId] = on;
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Saved, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    /// <summary>Server start: every player who chose off loses the Ray Guns and cells kept for them (a copy goes to removed/).</summary>
    public static void RemoveOff(Action<string> log)
    {
        foreach (string id in AtStart.Where(p => !p.Value).Select(p => p.Key).ToList())
        {
            try
            {
                string side = Path.Combine(ModDir, "profiles", id + ".json");
                if (!File.Exists(side))
                    continue;
                Directory.CreateDirectory(Path.Combine(ModDir, "removed"));
                File.Move(side, Path.Combine(ModDir, "removed", id + ".json"), true);
                log($"[Raygun] Profile {id} chose the Ray Gun for zombies only: its Ray Guns and cells removed (copy in removed/)");
            }
            catch (Exception e)
            {
                log($"[Raygun] Removing the Ray Gun items from profile {id} failed: {e.Message}");
            }
        }
    }
}

public record RaygunNormalGameRequest : IRequestData
{
    /// <summary>null: just ask; true/false: this player's pick (from the next server start).</summary>
    [JsonPropertyName("set")] public bool? Set { get; set; }
}

/// <summary>POST /raygun/normalgame {set?}: the caller's pick. Replies on now, the saved pick, and whether they've picked.</summary>
[Injectable(TypePriority = OnLoadOrder.Routers)]
public class RaygunNormalGameRouter(JsonUtil jsonUtil, HttpResponseUtil httpResponseUtil) : StaticRouter(jsonUtil, [
    new RouteAction<RaygunNormalGameRequest>(
        "/raygun/normalgame",
        (url, info, sessionId, output, cancellationToken) =>
        {
            string id = sessionId.ToString();
            if (info?.Set is bool on)
                RaygunNormalGame.Set(id, on);
            bool? next = RaygunNormalGame.Next(id);
            return ValueTask.FromResult(httpResponseUtil.NoBody(new Dictionary<string, object>
            {
                ["now"] = RaygunNormalGame.Now(id),
                ["next"] = next ?? RaygunNormalGame.Now(id),
                ["chosen"] = next != null,
            }));
        }
    ),
]) { }
