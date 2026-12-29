using ArgosHome.Core.Adb;
using ArgosHome.Core.Processes;

namespace ArgosHome.Core.Tests;

/// <summary>Answers adb calls from a script: the first rule whose arguments match wins.</summary>
internal sealed class FakeProcessRunner : IProcessRunner
{
    private readonly List<(Func<IReadOnlyList<string>, bool> Match, Func<ProcessResult> Result)> _rules = [];

    public List<string> Calls { get; } = [];

    public FakeProcessRunner On(string joinedArgs, string stdout, string stderr = "", int exitCode = 0)
    {
        _rules.Add((args => string.Join(' ', args) == joinedArgs, () => new ProcessResult(exitCode, stdout, stderr, false)));
        return this;
    }

    /// <summary>Answers every call that starts with these arguments (after the more specific rules added before it).</summary>
    public FakeProcessRunner OnPrefix(string joinedArgsPrefix, string stdout)
    {
        _rules.Add((args => string.Join(' ', args).StartsWith(joinedArgsPrefix, StringComparison.Ordinal), () => new ProcessResult(0, stdout, "", false)));
        return this;
    }

    /// <summary>Like <see cref="On"/>, but wins over the rules added before it.</summary>
    public FakeProcessRunner OnFirst(string joinedArgs, string stdout)
    {
        _rules.Insert(0, (args => string.Join(' ', args) == joinedArgs, () => new ProcessResult(0, stdout, "", false)));
        return this;
    }

    /// <summary>Returns each output in turn on successive calls; the last one repeats.</summary>
    public FakeProcessRunner OnSequence(string joinedArgs, params string[] stdouts)
    {
        var index = 0;
        _rules.Add((args => string.Join(' ', args) == joinedArgs, () =>
        {
            var output = stdouts[Math.Min(index, stdouts.Length - 1)];
            index++;
            return new ProcessResult(0, output, "", false);
        }));
        return this;
    }

    public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        // Several commands in one adb process: each is answered (and recorded) as if it had run on its own.
        if (arguments is [var s, var serial, "shell", var batch] && batch.Contains(AdbClient.Separator, StringComparison.Ordinal))
        {
            Processes++;
            var answers = batch.Split(AdbClient.Separator).Select(c => Answer([s, serial, "shell", c]).StdOut);
            return Task.FromResult(new ProcessResult(0, string.Join("\n@@argos-home@@\n", answers), "", false));
        }
        Processes++;
        return Task.FromResult(Answer(arguments));
    }

    /// <summary>How many times adb.exe would have been started.</summary>
    public int Processes { get; private set; }

    private ProcessResult Answer(IReadOnlyList<string> arguments)
    {
        Calls.Add(string.Join(' ', arguments));
        foreach (var (match, result) in _rules)
        {
            if (match(arguments)) return result();
        }
        return new ProcessResult(1, "", $"unexpected call: {string.Join(' ', arguments)}", false);
    }
}
