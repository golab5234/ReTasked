using ReTasked.Core.Format;

namespace ReTasked.Core.Model;

/// <summary>Edits a private timeline. Each action owns the delay immediately before it.</summary>
public sealed class MacroEditor(Macro source)
{
    private readonly List<MacroAction> _actions = [.. source.Actions];

    public IReadOnlyList<MacroAction> Actions => _actions;

    public bool ReadOnly { get; } = source.Actions.Any(a => a is UnknownAction);

    public bool GameMode => Playback.ActionTranslator.IsGameMode(_actions);

    private long Before(int index) => index == 0 ? 0 : _actions[index - 1].TimeUs;

    public long Delay(int index) => _actions[index].TimeUs - Before(index);

    public bool Change(int index, MacroAction action, long delay) => Write(index, action, delay, false);

    public bool Insert(int index, MacroAction action, long delay) => Write(index, action, delay, true);

    private bool Write(int index, MacroAction action, long delay, bool insert)
    {
        if (ReadOnly || action is UnknownAction || delay < 0 || delay > ActionCodec.MaxTimeUs)
        {
            return false;
        }

        if ((!insert && action.GetType() != _actions[index].GetType())
            || (insert && action is MouseMoveAction && GameMode)
            || (insert && action is MouseDeltaAction && !GameMode && _actions.Any(a => a is MouseMoveAction or MouseButtonAction)))
        {
            return false;
        }

        long shift = delay - (insert ? 0 : Delay(index));
        if (Before(_actions.Count) + shift > ActionCodec.MaxTimeUs)
        {
            return false;
        }

        var updated = action.AtTime(Before(index) + delay, insert ? action.Extra : _actions[index].Extra);
        if (insert)
        {
            _actions.Insert(index, updated);
        }
        else
        {
            _actions[index] = updated;
        }

        Shift(index + 1, shift);
        return true;
    }

    public bool Delete(int index)
    {
        if (ReadOnly)
        {
            throw new InvalidOperationException("Unknown actions cannot be retimed.");
        }

        // The last relative move determines whether clicks use the cursor or the stored coordinates.
        if (_actions[index] is MouseDeltaAction && _actions.Count(a => a is MouseDeltaAction) == 1
            && _actions.Any(a => a is MouseButtonAction))
        {
            return false;
        }

        long delay = Delay(index);
        _actions.RemoveAt(index);
        Shift(index, -delay);
        return true;
    }

    private void Shift(int start, long offset)
    {
        if (offset == 0)
        {
            return;
        }

        for (int i = start; i < _actions.Count; i++)
        {
            var a = _actions[i];
            _actions[i] = a.AtTime(a.TimeUs + offset, a.Extra);
        }
    }

    public Macro Build()
    {
        var result = new Macro { Name = source.Name };
        result.Actions.AddRange(_actions);
        result.Capabilities.AddRange(source.Capabilities);
        foreach (var pair in source.Extra)
        {
            result.Extra.Add(pair.Key, pair.Value?.DeepClone());
        }

        foreach (var pair in source.Streams)
        {
            result.Streams.Add(pair.Key, pair.Value);
        }

        foreach (var pair in source.Images)
        {
            result.Images.Add(pair.Key, pair.Value);
        }

        return result;
    }
}
