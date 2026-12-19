using System.Text.Json;

namespace StsLab;

// Only the model identity and aggregate session results cross the desktop boundary.
// Temporary files never live in the game installation.
internal static class DesktopFiles
{
    private static string Folder(string? localData)
    {
        string directory = localData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(directory)) throw new IOException("Local app data folder unavailable");
        return Directory.CreateDirectory(Path.Combine(directory, "Slay2Pilot")).FullName;
    }

    internal static void Handshake(IReadOnlyDictionary<string, string> config, string? localData = null)
    {
        try
        {
            var destination = Path.Combine(Folder(localData), "handshake.json");
            var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(new
                {
                    endpoint = config["endpoint"], model_sha256 = config["model_sha256"]
                }));
                File.Move(temp, destination, overwrite: true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        catch (Exception e) { System.Diagnostics.Trace.TraceWarning($"[Slay2Pilot] Handshake: {e.Message}"); }
    }

    internal static void AppendSummary(RunSummary summary, string? localData = null)
    {
        try
        {
            File.AppendAllText(Path.Combine(Folder(localData), "history.jsonl"), JsonSerializer.Serialize(summary) + "\n");
        }
        catch (Exception e) { System.Diagnostics.Trace.TraceWarning($"[Slay2Pilot] History: {e.Message}"); }
    }
}
