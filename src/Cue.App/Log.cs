using System.IO;

namespace Cue.App;

/// <summary>Appends errors to %LOCALAPPDATA%\Cue\cue.log (kept under 1 MB) so problems can be reported.</summary>
public static class Log
{
    public static readonly string Path = System.IO.Path.Combine(Controller.DataFolder, "cue.log");
    private static readonly Lock Gate = new();

    public static void Error(Exception? ex) => Write("ERROR " + ex);

    public static void Info(string message) => Write("INFO " + message);

    private static void Write(string line)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Controller.DataFolder);
                if (File.Exists(Path) && new FileInfo(Path).Length > 1_000_000) File.Delete(Path);
                File.AppendAllText(Path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
