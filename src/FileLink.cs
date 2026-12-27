using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SnipPro;

/// <summary>Opening files from outside: by a double click on a project, and by handing a file to the copy of SnipPro that already runs.</summary>
static class FileLink
{
    internal static string Classes = @"Software\Classes";
    const string Kind = "SnipPro.Project";

    [DllImport("shell32.dll")] static extern void SHChangeNotify(int what, int flags, nint one, nint two);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);

    static string Command => $"\"{Environment.ProcessPath}\" \"%1\"";

    /// <summary>Whether a double click on a .snippro file opens it here.</summary>
    public static bool Linked
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{Classes}\{Kind}\shell\open\command");
            using var ending = Registry.CurrentUser.OpenSubKey($@"{Classes}\.snippro");
            return key?.GetValue(null) as string == Command && ending?.GetValue(null) as string == Kind;
        }
        set
        {
            if (value)
            {
                using (var kind = Registry.CurrentUser.CreateSubKey($@"{Classes}\{Kind}")) kind.SetValue(null, T("SnipPro project"));
                using (var icon = Registry.CurrentUser.CreateSubKey($@"{Classes}\{Kind}\DefaultIcon")) icon.SetValue(null, $"\"{Environment.ProcessPath}\",0");
                using (var open = Registry.CurrentUser.CreateSubKey($@"{Classes}\{Kind}\shell\open\command")) open.SetValue(null, Command);
                using var ending = Registry.CurrentUser.CreateSubKey($@"{Classes}\.snippro");
                ending.SetValue(null, Kind);
            }
            else
            {
                Registry.CurrentUser.DeleteSubKeyTree($@"{Classes}\{Kind}", false);
                using var ending = Registry.CurrentUser.OpenSubKey($@"{Classes}\.snippro", writable: true);
                // Another program may have taken it over meanwhile.
                if (ending?.GetValue(null) as string == Kind) ending.DeleteValue("", false);
            }
            const int associationsChanged = 0x08000000;
            SHChangeNotify(associationsChanged, 0, 0, 0);
        }
    }

    /// <summary>The files among the start options.</summary>
    public static string[] FilesIn(IEnumerable<string> options) => [.. options.Where(o => !o.StartsWith("--") && File.Exists(o)).Select(Path.GetFullPath)];

    /// <summary>Each user and each session has a copy of its own.</summary>
    static string Pipe => $"SnipPro.Open.{Environment.UserName}.{Process.GetCurrentProcess().SessionId}";

    /// <summary>Hands files to the copy that runs. False when it does not answer.</summary>
    public static bool Send(string[] files)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(3000);
            // Windows only lets the program in front hand that place on.
            AllowSetForegroundWindow(-1);
            using var writer = new StreamWriter(pipe);
            foreach (string file in files) writer.WriteLine(file);
            return true;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Waits for files from later starts, for as long as SnipPro runs.</summary>
    public static async void Listen(Action<string[]> open)
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(Pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync();
                using var reader = new StreamReader(pipe);
                var lines = (await reader.ReadToEndAsync()).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
                if (FilesIn(lines) is { Length: > 0 } files) open(files);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(1000); }
        }
    }
}
