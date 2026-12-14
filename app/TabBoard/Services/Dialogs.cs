using System.Text.Json.Nodes;
using TabBoard.Core.Protocol;
using TabBoard.Views;
using static TabBoard.Views.Sheet;

namespace TabBoard.Services;

/// <summary>Dialogs on the current page, so view models stay free of page references. They are the
/// app's own sheets (see <see cref="Sheet"/>), not the platform's, so they match the board.</summary>
public sealed class Dialogs
{
    private static Page Page => Shell.Current?.CurrentPage ?? Application.Current!.Windows[0].Page!;

    public Task AlertAsync(string title, string message) =>
        ShowAsync(new Sheet(title, message, [new Choice("OK", Kind.Secondary, "OK")]));

    public async Task<bool> ConfirmAsync(string title, string message, string accept) =>
        await ShowAsync(new Sheet(title, message, [new Choice("Cancel", Kind.Ghost), new Choice(accept, Kind.Primary, accept)])) == accept;

    public Task<string?> PromptAsync(string title, string message, string accept, string? placeholder = null, int maxLength = -1, Keyboard? keyboard = null, string initial = "") =>
        ShowAsync(new Sheet(title, message, [new Choice("Cancel", Kind.Ghost), new Choice(accept, Kind.Primary)],
            placeholder: placeholder, maxLength: maxLength, keyboard: keyboard, initial: initial, acceptText: accept));

    public Task<string?> ChooseAsync(string title, params string[] options) =>
        ShowAsync(new Sheet(title, null, [.. options.Select(o => new Choice(o, Kind.Secondary, o)), new Choice("Cancel", Kind.Ghost)], stacked: true));

    private static Task<string?> ShowAsync(Sheet sheet) => SheetHost.ShowAsync(Page, sheet);
}


/// <summary>
/// Runs an action on the PC the way every screen does it: refuse early when actions are off,
/// ask the person to confirm, then report a refusal plainly.
/// </summary>
public sealed class ActionRunner(ConnectionService connection, Dialogs dialogs)
{
    /// <summary>Runs an action on the PC. Pass a null <paramref name="confirmTitle"/> to skip the confirmation.</summary>
    public async Task<ActionResult?> RunAsync(string action, JsonObject parameters, string? confirmTitle, string confirmMessage, string accept)
    {
        var client = connection.Client;
        if (action != Wire.Actions.TerminalRead && !client.ActionsAllowed)
        {
            await dialogs.AlertAsync("Actions are off", "Turn on \"Allow actions from tablets\" in Orca: Settings → Plugins → TabBoard.");
            return null;
        }
        if (confirmTitle is not null && !await dialogs.ConfirmAsync(confirmTitle, confirmMessage, accept)) return null;
        var result = await client.RunActionAsync(action, parameters);
        if (!result.Ok) await dialogs.AlertAsync("Not done", result.ErrorMessage ?? result.ErrorCode ?? "The PC refused.");
        return result;
    }
}
