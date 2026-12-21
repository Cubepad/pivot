namespace Pivot.Core.StatSearch;

/// <summary>The on-device model behind the user's switch: while it is off, the model looks unavailable to advanced search.</summary>
public sealed class SwitchedModel(ILocalModel inner, Func<bool> isOn) : ILocalModel
{
    /// <summary>The model itself, whatever the switch says.</summary>
    public ILocalModel Inner => inner;

    public LocalModelState State => isOn() ? inner.State : LocalModelState.Unavailable;

    public Task<bool> SetUpAsync(CancellationToken ct) => inner.SetUpAsync(ct);

    public void Prepare()
    {
        if (isOn()) inner.Prepare();
    }

    public Task<string?> AskAsync(string prompt, string schema, CancellationToken ct) =>
        isOn() ? inner.AskAsync(prompt, schema, ct) : Task.FromResult<string?>(null);
}
