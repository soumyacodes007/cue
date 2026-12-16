using Cue.Core.Checklist;
using Cue.Core.Script;
using Cue.Core.Settings;

namespace Cue.App;

/// <summary>What is being presented, script or checklist, behind one set of verbs.</summary>
public abstract class Presentation
{
    public abstract CueMode Mode { get; }

    /// <summary>The text it was made from, so an unchanged script resumes where it was.</summary>
    public required string Source { get; init; }

    public abstract bool IsFinished { get; }
    public abstract bool IsEmpty { get; }

    /// <summary>Words said so far (script) or points covered (checklist).</summary>
    public abstract int Done { get; }
    public abstract int Total { get; }

    public abstract event Action? Moved;

    public abstract void HearPartial(string text);
    public abstract void HearFinal(string text);
    public abstract void Back();
    public abstract void Forward();
    public abstract void Nudge(int steps);
    public abstract void Restart();

    /// <summary>Listening stopped mid-utterance (pause); the next words begin a new one.</summary>
    public abstract void EndUtterance();

    public static Presentation Create(CueMode mode, string text) => mode switch
    {
        CueMode.Checklist => new ChecklistPresentation(new ChecklistSession(text)) { Source = text },
        _ => new ScriptPresentation(new ScriptSession(text)) { Source = text },
    };
}

public sealed class ScriptPresentation(ScriptSession session) : Presentation
{
    public ScriptSession Session { get; } = session;
    public override CueMode Mode => CueMode.Script;
    public override bool IsFinished => Session.IsFinished;
    public override bool IsEmpty => Total == 0;   // a script of only [cues] has nothing to follow
    public override int Done => Session.Follower.SpokenWordsBefore(Session.Position);
    public override void EndUtterance() => Session.EndUtterance();
    public override int Total => Session.Follower.SpokenWords;

    public override event Action? Moved
    {
        add => Session.Moved += value;
        remove => Session.Moved -= value;
    }

    public override void HearPartial(string text) => Session.Partial(text);
    public override void HearFinal(string text) => Session.Final(text);
    public override void Back() => Session.PreviousSentence();
    public override void Forward() => Session.NextSentence();
    public override void Nudge(int steps) => Session.Nudge(steps);
    public override void Restart() => Session.Restart();
}

public sealed class ChecklistPresentation(ChecklistSession session) : Presentation
{
    public ChecklistSession Session { get; } = session;
    public override CueMode Mode => CueMode.Checklist;
    public override bool IsFinished => Session.IsFinished;
    public override bool IsEmpty => Session.Items.Count == 0;
    public override int Done => Session.Position;
    public override void EndUtterance() => Session.EndUtterance();
    public override int Total => Session.Items.Count;

    public override event Action? Moved
    {
        add => Session.Moved += value;
        remove => Session.Moved -= value;
    }

    public override void HearPartial(string text) => Session.Partial(text);
    public override void HearFinal(string text) => Session.Final(text);
    public override void Back() => Session.Back();
    public override void Forward() => Session.Tick();
    public override void Nudge(int steps)
    {
        if (steps > 0) Session.Tick();
        else Session.Back();
    }
    public override void Restart() => Session.Restart();
}
