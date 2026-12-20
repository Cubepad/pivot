using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Pivot.Core.ViewModels;

namespace Pivot.App.Views;

/// <summary>
/// The "+" add-to-Compare action shared by the Game and Team pages: adds the player and shows a short note in an
/// InfoBar that closes itself after about three seconds. Call <see cref="Stop"/> when the page unloads.
/// </summary>
internal sealed class CompareNote
{
    private readonly InfoBar _bar;
    private DispatcherQueueTimer? _timer;

    public CompareNote(InfoBar bar) => _bar = bar;

    /// <summary>Adds the player to Compare and returns the note to show. Database failures propagate.</summary>
    public static string Add(CompareViewModel compare, int playerId, string name)
    {
        if (compare.AddPlayer(playerId)) return $"Added {name} to Compare";
        if (compare.Players.Any(p => p.PlayerId == playerId)) return $"{name} is already in Compare";
        if (compare.Players.Count >= CompareViewModel.MaxPlayers) return $"Compare already has {CompareViewModel.MaxPlayers} players";
        return $"Couldn't add {name} to Compare"; // not in the local players table, or a database failure
    }

    public void Show(string text)
    {
        _bar.Title = text;
        _bar.Message = "";
        _bar.IsOpen = true;
        if (_timer == null)
        {
            _timer = _bar.DispatcherQueue.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(3);
            _timer.IsRepeating = false;
            _timer.Tick += (_, _) => _bar.IsOpen = false;
        }
        _timer.Stop(); // restart the countdown for a new note
        _timer.Start();
    }

    public void Stop() => _timer?.Stop();
}
