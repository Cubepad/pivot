using Microsoft.Windows.AI;
using Microsoft.Windows.AI.Text;
using Pivot.Core.StatSearch;

namespace Pivot.App;

/// <summary>
/// Windows' own language model (Phi Silica), which runs on a Copilot+ PC's neural processor. Nothing leaves the computer.
/// On other PCs, or when the user has turned it off, it reports Unavailable and advanced search reads questions by itself.
/// </summary>
internal sealed class LocalLanguageModel : ILocalModel
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(25);
    private readonly SemaphoreSlim _gate = new(1, 1); // one question at a time
    private LanguageModel? _model;

    public LocalModelState State
    {
        get
        {
            try
            {
                return LanguageModel.GetReadyState() switch
                {
                    AIFeatureReadyState.Ready => LocalModelState.Ready,
                    AIFeatureReadyState.NotReady => LocalModelState.NeedsSetup,
                    _ => LocalModelState.Unavailable,
                };
            }
            catch (Exception) { return LocalModelState.Unavailable; } // a Windows version without it
        }
    }

    public async Task<bool> SetUpAsync(CancellationToken ct) =>
        (await LanguageModel.EnsureReadyAsync().AsTask(ct)).Status == AIFeatureReadyResultState.Success;

    public void Prepare() => _ = Task.Run(async () =>
    {
        if (State != LocalModelState.Ready) return;
        await _gate.WaitAsync().ConfigureAwait(false);
        try { _model ??= await LanguageModel.CreateAsync(); }
        catch (Exception ex) { App.Log(ex, "Loading the on-device model failed"); }
        finally { _gate.Release(); }
    });

    public async Task<string?> AskAsync(string prompt, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Limit);
        try { await _gate.WaitAsync(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; } // still loading
        try
        {
            var model = _model ??= await LanguageModel.CreateAsync().AsTask(timeout.Token).ConfigureAwait(false);
            var options = new LanguageModelOptions { Temperature = 0.1f, TopK = 1 }; // the same question, the same answer
            // One line is all there is to say; anything after it is the model talking to itself.
            var text = "";
            var lineDone = false;
            var asking = model.GenerateResponseAsync(prompt, options);
            asking.Progress = (operation, part) =>
            {
                text += part;
                if (lineDone || !StatQueryModel.IsDone(text)) return;
                lineDone = true;
                operation.Cancel();
            };
            try
            {
                var result = await asking.AsTask(timeout.Token).ConfigureAwait(false);
                if (result.Status == LanguageModelResponseStatus.Complete) return result.Text;
                // Refusing is an answer too: "10 bombs" sets off its content filter.
                if (result.Status is LanguageModelResponseStatus.PromptBlockedByContentModeration or LanguageModelResponseStatus.ResponseBlockedByContentModeration) return null;
                App.Log(result.ExtendedError, $"The on-device model gave no answer: {result.Status}");
            }
            catch (OperationCanceledException) when (lineDone) { return text; }
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            App.Log(ex, "The on-device model failed");
            _model = null; // the next question starts afresh
            return null;
        }
        finally { _gate.Release(); }
    }
}
