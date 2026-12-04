using System.Windows.Threading;
using static TopZ_AutoClicker.Native.NativeMethods;

namespace TopZ_AutoClicker.Input;

/// <summary>
/// Safety stop for runaway clicking: notices programs being opened during a run.
/// A new program counts when
/// - it was started by Explorer (the desktop, a folder, the taskbar or Start), or
/// - it is a newly started process that shows a window of its own.
/// Background processes (Windows services, updaters, browser helper processes) don't count.
/// When <c>maxPrograms</c> count within the time window, <see cref="Tripped"/> fires once.
/// </summary>
public sealed class ProgramLaunchWatcher
{
    /// <summary>How long after starting a new process may still open its first window and count.</summary>
    private static readonly TimeSpan WindowGracePeriod = TimeSpan.FromSeconds(15);

    private readonly DispatcherTimer _timer;
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private HashSet<uint> _previous = new();
    private readonly Dictionary<uint, (string Name, DateTime Seen)> _pending = new();
    private readonly List<(DateTime At, string Name)> _launches = new();
    private int _maxPrograms;
    private TimeSpan _window;
    private bool _active;

    /// <summary>Raised on the UI thread with the names of the programs that were opened.</summary>
    public event Action<IReadOnlyList<string>>? Tripped;

    public ProgramLaunchWatcher()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(150) };
        _timer.Tick += (_, _) => Poll();
    }

    public void Start(int maxPrograms, TimeSpan window)
    {
        _maxPrograms = Math.Max(1, maxPrograms);
        _window = window;
        _pending.Clear();
        _launches.Clear();
        _previous = TakeSnapshot().Select(p => p.Pid).ToHashSet();
        _active = true;
        _timer.Start();
    }

    public void Stop()
    {
        _active = false;
        _timer.Stop();
        _pending.Clear();
    }

    private void Poll()
    {
        if (!_active) return;
        var now = DateTime.UtcNow;
        var snapshot = TakeSnapshot();
        var current = snapshot.Select(p => p.Pid).ToHashSet();

        var explorers = snapshot
            .Where(p => p.Name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Pid)
            .ToHashSet();

        // Processes that were not there at the previous poll. Comparing with the previous poll
        // (not with the start) also catches a process id that Windows reused.
        foreach (var p in snapshot)
        {
            if (_previous.Contains(p.Pid) || p.Pid == _ownPid) continue;
            if (explorers.Contains(p.ParentPid)) Count(now, p.Name);
            else _pending[p.Pid] = (p.Name, now);
        }
        _previous = current;

        // New processes that were not started by Explorer count once they show a window.
        if (_pending.Count > 0)
        {
            var withWindow = ProcessesWithVisibleWindows();
            foreach (var (pid, info) in _pending.ToList())
            {
                if (withWindow.Contains(pid))
                {
                    _pending.Remove(pid);
                    Count(now, info.Name);
                }
                else if (!current.Contains(pid) || now - info.Seen > WindowGracePeriod)
                {
                    _pending.Remove(pid);
                }
            }
        }

        _launches.RemoveAll(l => now - l.At > _window);
        if (_active && _launches.Count >= _maxPrograms)
        {
            var names = _launches.Select(l => l.Name).ToList();
            Stop();
            Tripped?.Invoke(names);
        }
    }

    private void Count(DateTime at, string name) => _launches.Add((at, name));

    private static List<(uint Pid, uint ParentPid, string Name)> TakeSnapshot()
    {
        var result = new List<(uint, uint, string)>();
        var snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == INVALID_HANDLE_VALUE || snap == IntPtr.Zero) return result;
        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<PROCESSENTRY32W>() };
            if (!Process32FirstW(snap, ref entry)) return result;
            do
            {
                result.Add((entry.th32ProcessID, entry.th32ParentProcessID, entry.szExeFile));
            } while (Process32NextW(snap, ref entry));
        }
        finally
        {
            CloseHandle(snap);
        }
        return result;
    }

    /// <summary>Process ids that own a visible, unowned top-level window (a "real" app window).</summary>
    private static HashSet<uint> ProcessesWithVisibleWindows()
    {
        var pids = new HashSet<uint>();
        EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && GetWindow(hwnd, GW_OWNER) == IntPtr.Zero)
            {
                var exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
                if ((exStyle & WS_EX_TOOLWINDOW) == 0)
                {
                    GetWindowThreadProcessId(hwnd, out var pid);
                    pids.Add(pid);
                }
            }
            return true;
        }, IntPtr.Zero);
        return pids;
    }
}
