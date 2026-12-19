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
            var row = JsonSerializer.SerializeToUtf8Bytes(summary);
            using var history = new FileStream(Path.Combine(Folder(localData), "history.jsonl"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            // An interrupted final write (or a complete row without a newline)
            // must not swallow this run. Preserve every byte of the old file.
            if (history.Length > 0)
            {
                history.Seek(-1, SeekOrigin.End);
                if (history.ReadByte() != '\n') history.WriteByte((byte)'\n');
            }
            history.Write(row);
            history.WriteByte((byte)'\n');
        }
        catch (Exception e) { System.Diagnostics.Trace.TraceWarning($"[Slay2Pilot] History: {e.Message}"); }
    }
}
