namespace ArgosHome.Core.Jobs;

public enum JobState { Running, Done, Failed }

public enum LogKind { Info, Ok, Warning, Error }

public sealed record LogLine(DateTimeOffset At, string Text, LogKind Kind);

/// <summary>What the page asks for while the console popup is open: the lines it has not seen yet.</summary>
public sealed record JobSnapshot(string Id, string Title, JobState State, int Progress, string? Summary, IReadOnlyList<LogLine> Lines, int Next);

/// <summary>A change running on the Fire Stick, with its log.</summary>
public sealed class Job(string id, string title, TimeProvider time)
{
    private readonly Lock _lock = new();
    private readonly List<LogLine> _lines = [];
    private JobState _state = JobState.Running;
    private int _progress;
    private string? _summary;

    public string Id { get; } = id;
    public string Title { get; } = title;

    public void Log(string text, LogKind kind = LogKind.Info)
    {
        lock (_lock) _lines.Add(new LogLine(time.GetLocalNow(), text, kind));
    }

    public void SetProgress(int done, int total)
    {
        lock (_lock) _progress = total <= 0 ? 100 : Math.Clamp(done * 100 / total, 0, 100);
    }

    public void Finish(string summary, bool failed = false)
    {
        lock (_lock)
        {
            _summary = summary;
            _state = failed ? JobState.Failed : JobState.Done;
            if (!failed) _progress = 100;
        }
    }

    public JobSnapshot Snapshot(int from)
    {
        lock (_lock)
        {
            var start = Math.Clamp(from, 0, _lines.Count);
            return new JobSnapshot(Id, Title, _state, _progress, _summary, _lines.Skip(start).ToList(), _lines.Count);
        }
    }
}

/// <summary>
/// Runs one change at a time in the background, so closing the popup or a slow request never cuts a change in half.
/// </summary>
public sealed class JobManager(TimeProvider time)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Job> _jobs = [];
    private Job? _running;

    public JobManager() : this(TimeProvider.System)
    {
    }

    public bool IsBusy
    {
        get { lock (_lock) return _running is not null; }
    }

    /// <summary>Starts the work unless another change is still running.</summary>
    public Job? TryStart(string title, Func<Job, Task> work)
    {
        Job job;
        lock (_lock)
        {
            if (_running is not null) return null;
            job = new Job(Guid.NewGuid().ToString("N"), title, time);
            _jobs[job.Id] = job;
            _running = job;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await work(job);
                if (job.Snapshot(int.MaxValue).State == JobState.Running) job.Finish("Hecho.");
            }
            catch (Exception ex)
            {
                job.Log(ex.Message, LogKind.Error);
                job.Finish("No se ha podido terminar. Lo que ya estaba hecho se queda así; puedes deshacerlo desde Copias de seguridad.", failed: true);
            }
            finally
            {
                lock (_lock) _running = null;
            }
        });
        return job;
    }

    public Job? Get(string id)
    {
        lock (_lock) return _jobs.GetValueOrDefault(id);
    }
}
