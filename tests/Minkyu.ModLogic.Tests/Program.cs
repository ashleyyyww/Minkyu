using Minkyu.Mods;
using Newtonsoft.Json.Linq;

var thief = ScoreboardEntry.Parse(JObject.Parse("""{"play":{"character_uid":36,"character_skill_uid":3,"elfin_uid":2,"score":1234}}"""));
if (thief?.Character != 36 || thief.Elfin != 2 || thief.Score != 1234) throw new Exception("Copied skill replaced the equipped character.");
Console.WriteLine("PASS copied skill preserves Phantom Thief Rin identity");
var ordinary = ScoreboardEntry.Parse(JObject.Parse("""{"detail":{"character_uid":"4","elfin_uid":"-1","score":"42"}}"""));
if (ordinary?.Character != 4 || ordinary.Elfin != -1 || ordinary.Score != 42) throw new Exception("Ordinary leaderboard entry changed.");
Console.WriteLine("PASS standard and no-elfin leaderboard entries");
var invalidElfin = ScoreboardEntry.Parse(JObject.Parse("""{"play":{"character_uid":4,"elfin_uid":-12}}"""));
if (invalidElfin?.Elfin != -1) throw new Exception("Invalid negative elfin retained.");
if (ScoreboardEntry.Parse(JObject.Parse("""{"detail":null}""")) != null) throw new Exception("Missing loadout accepted.");
if (ScoreboardEntry.Parse(JObject.Parse("""{"play":{"character_uid":{}}}""")) != null) throw new Exception("Invalid character accepted.");
var malformed = ScoreboardEntry.Parse(JObject.Parse("""{"play":{"character_uid":4,"elfin_uid":[],"score":{}}}"""));
if (malformed?.Elfin != -1 || malformed.Score != 0) throw new Exception("Invalid optional fields did not use defaults.");
Console.WriteLine("PASS malformed loadouts handled safely");

var settingsRoot = Path.Combine(Path.GetTempPath(), "MinkyuSettingsTests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(settingsRoot);
try
{
    var settingsPath = Path.Combine(settingsRoot, "settings.json");
    var settings = new ModSettings(settingsPath);
    foreach (var setting in ModSettings.Definitions)
    {
        var actual = setting.Default switch
        {
            bool => JToken.FromObject(settings.Get<bool>(setting.Key)),
            int => JToken.FromObject(settings.Get<int>(setting.Key)),
            _ => JToken.FromObject(settings.Get<string>(setting.Key))
        };
        if (!JToken.DeepEquals(actual, JToken.FromObject(setting.Default))) throw new Exception("Default changed: " + setting.Key);
    }
    Console.WriteLine("PASS all setting defaults retain their original types and values");
    var changes = 0;
    settings.Changed += () => changes++;
    // A directory blocks writes, proving an unchanged setting performs no I/O.
    Directory.CreateDirectory(settingsPath + ".pending");
    settings.Set("Characters.Enabled", false);
    if (changes != 0 || File.Exists(settingsPath)) throw new Exception("Unchanged setting was saved.");
    try { settings.Set("Characters.Enabled", true); throw new Exception("Write failure ignored."); }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    if (settings.Get<bool>("Characters.Enabled") || changes != 0) throw new Exception("Failed save changed active settings.");
    Directory.Delete(settingsPath + ".pending");
    Console.WriteLine("PASS unchanged settings skip disk writes; failed saves preserve active values");
    settings.Set("Characters.Enabled", true);
    settings.Set("Info.Size", 999);
    settings.Set("Info.Color", "Invalid");
    var reloaded = new ModSettings(settingsPath);
    if (!reloaded.Get<bool>("Characters.Enabled") || reloaded.Get<int>("Info.Size") != 48 || reloaded.Get<string>("Info.Color") != "White") throw new Exception("Setting validation or persistence changed.");
    if (changes != 2) throw new Exception("Settings notifications were duplicated.");
    Console.WriteLine("PASS setting validation, persistence and single change notifications");
}
finally { Directory.Delete(settingsRoot, true); }
