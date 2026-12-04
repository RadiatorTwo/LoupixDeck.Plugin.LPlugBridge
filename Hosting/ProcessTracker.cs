using System.Diagnostics;
using System.Globalization;

namespace LoupixDeck.Plugin.LPlugBridge.Hosting;

/// <summary>
/// Remembers the plugin processes this bridge started, in a file, so that processes left over
/// from a LoupixDeck that was killed are ended on the next start. A process is only ended when
/// its start time still matches, so a reused process id is never touched.
/// </summary>
public sealed class ProcessTracker(string file)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<int, long> _running = [];

    /// <summary>Ends the processes a previous run left behind and forgets them.</summary>
    public int EndLeftovers()
    {
        int ended = 0;
        foreach ((int pid, long started) in Read())
        {
            try
            {
                using Process process = Process.GetProcessById(pid);
                if (process.StartTime.ToUniversalTime().Ticks != started)
                    continue;

                process.Kill(entireProcessTree: true);
                ended++;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException
                                           or System.ComponentModel.Win32Exception or NotSupportedException)
            {
            }
        }

        lock (_gate)
        {
            _running.Clear();
            Write();
        }

        return ended;
    }

    public void Add(Process process)
    {
        long started;
        try
        {
            started = process.StartTime.ToUniversalTime().Ticks;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
                                       or NotSupportedException)
        {
            return;
        }

        lock (_gate)
        {
            _running[process.Id] = started;
            Write();
        }
    }

    public void Remove(int pid)
    {
        lock (_gate)
        {
            if (_running.Remove(pid))
                Write();
        }
    }

    private IEnumerable<(int Pid, long Started)> Read()
    {
        if (!File.Exists(file))
            yield break;

        string[] lines;
        try
        {
            lines = File.ReadAllLines(file);
        }
        catch (IOException)
        {
            yield break;
        }

        foreach (string line in lines)
        {
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 &&
                int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) &&
                long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long started))
                yield return (pid, started);
        }
    }

    private void Write()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllLines(file, _running.Select(p =>
                p.Key.ToString(CultureInfo.InvariantCulture) + " " + p.Value.ToString(CultureInfo.InvariantCulture)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
