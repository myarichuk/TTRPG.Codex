using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using static Codex.Launcher.Strings;

namespace Codex.Launcher;

/// <summary>Picks an account and makes a one-time link that sets its new password (docs/SERVER_ACCESS_AND_VAULT.md 17): opened here, or
/// copied to send to the player.</summary>
public partial class ResetWindow : Window
{
    private readonly LauncherViewModel? model;
    private IReadOnlyList<LauncherAccount> accounts = [];
    private string noteKey = "Launcher.Reset.Loading";
    private string? path;
    private bool busy;
    private bool filling;

    public ResetWindow()
    {
        InitializeComponent();
        WindowText.Bind(this, Localize);
    }

    internal ResetWindow(LauncherViewModel model) : this()
    {
        this.model = model;
        Opened += async (_, _) =>
        {
            var found = await model.Controller.ListAccountsAsync();
            Show(found ?? [], found == null ? "Launcher.Reset.NoAnswer" : found.Count == 0 ? "Launcher.Reset.NoAccounts" : "Launcher.Reset.Unchanged");
        };
    }

    internal void Show(IReadOnlyList<LauncherAccount> found, string note)
    {
        accounts = found;
        noteKey = note;
        Localize();
        if (accounts.Count > 0) AccountBox.SelectedIndex = 0;
    }

    private void Localize()
    {
        Title = L["Launcher.Reset.Title"];
        Heading.Text = L["Launcher.Reset.Title"];
        Intro.Text = L["Launcher.Reset.Intro"];
        AutomationProperties.SetName(AccountBox, L["Launcher.Reset.Account"]);
        OpenButton.Content = L["Launcher.Reset.Open"];
        CopyButton.Content = L["Launcher.CopyLink"];
        DoneButton.Content = L["Launcher.Done"];

        filling = true; // the same account under a translated label is not a new choice
        var chosen = AccountBox.SelectedIndex;
        AccountBox.ItemsSource = accounts.Select(a => a.Off ? L["Launcher.Reset.Off", a.Name] : a.Admin ? L["Launcher.Reset.Admin", a.Name] : a.Name).ToList();
        AccountBox.SelectedIndex = chosen;
        filling = false;
        Refresh();
    }

    private void Refresh()
    {
        Note.Text = L[noteKey];
        AccountBox.IsEnabled = accounts.Count > 0 && !busy;
        OpenButton.IsEnabled = CopyButton.IsEnabled = AccountBox.SelectedIndex >= 0 && !busy;
        CopyButton.IsVisible = model?.PlayersUrl != null || model == null; // a link to "localhost" is no use to a player
    }

    private void OnAccountChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (filling) return;
        path = null;
        noteKey = "Launcher.Reset.Unchanged";
        Refresh();
    }

    // One link per choice: a newer one would stop the one already opened or copied from working.
    private async Task<string?> PathAsync()
    {
        if (path != null || model == null || AccountBox.SelectedIndex is not (>= 0 and var index)) return path;
        busy = true;
        Refresh();
        path = await model.Controller.RequestPasswordResetAsync(accounts[index].Id);
        busy = false;
        if (path == null) noteKey = "Launcher.Reset.NoAnswer";
        Refresh();
        return path;
    }

    private async void OnOpen(object? sender, RoutedEventArgs e)
    {
        if (await PathAsync() is not { } link) return;
        Shell.Open(model!.Settings.LocalUrl + link);
        noteKey = "Launcher.Reset.Opened";
        Refresh();
    }

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (model?.PlayersUrl is not { } address || await PathAsync() is not { } link || Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(address + link);
        noteKey = "Launcher.Reset.Copied";
        Refresh();
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
