using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using static Codex.Launcher.Strings;

namespace Codex.Launcher;

/// <summary>Says what the update will do and who it would disconnect, then does it on a click (<see cref="LauncherViewModel.UpdateAsync"/>).</summary>
public partial class UpdateWindow : Window
{
    private readonly LauncherViewModel? model;
    private readonly CancellationTokenSource closed = new();
    private string version = "";
    private int tables; // the running tables this window has warned about
    private (UpdateStep Step, int Percent)? running;
    private UpdateResult? problem;

    public UpdateWindow()
    {
        InitializeComponent();
        WindowText.Bind(this, Localize);
        Closed += (_, _) => closed.Cancel();
    }

    internal UpdateWindow(LauncherViewModel model) : this()
    {
        this.model = model;
        Show(model.Controller.NewVersion ?? "", 0);
        Opened += async (_, _) => Show(version, await model.Controller.LiveTablesAsync() ?? 0);
    }

    internal void Show(string newVersion, int tables)
    {
        (version, this.tables) = (newVersion, tables);
        Localize();
    }

    private void Localize()
    {
        Title = L["Launcher.Update.Title", version];
        Heading.Text = L["Launcher.Update.Title", version];
        Intro.Text = OperatingSystem.IsMacOS() ? L["Launcher.Update.Intro"] + " " + L["Launcher.Update.IntroMac"] : L["Launcher.Update.Intro"];
        DownloadButton.Content = L["Launcher.Update.Download"];
        CancelButton.Content = running == null ? L["Launcher.Update.NotNow"] : L["Launcher.Funnel.Cancel"];
        AutomationProperties.SetName(Bar, L["Launcher.Update.Title", version]);
        Refresh();
    }

    private void Refresh()
    {
        Warning.Text = problem switch
        {
            UpdateResult.DownloadFailed => L["Launcher.Update.DownloadFailed"],
            UpdateResult.BackupFailed => L["Launcher.Update.BackupFailed"],
            UpdateResult.InstallFailed => L["Launcher.Update.InstallFailed"],
            _ => tables > 0 ? L["Launcher.Update.Live"] : null,
        };
        Warning.IsVisible = Warning.Text != null;
        Status.Text = running?.Step switch
        {
            UpdateStep.Downloading => L["Launcher.Update.Downloading", running.Value.Percent],
            UpdateStep.BackingUp => L["Launcher.Update.BackingUp"],
            UpdateStep.Installing => L["Launcher.Update.Installing"],
            _ => null,
        };
        Status.IsVisible = Bar.IsVisible = running != null;
        Bar.IsIndeterminate = running?.Step != UpdateStep.Downloading;
        Bar.Value = running?.Percent ?? 0;
        GoButton.Content = problem is null or UpdateResult.TableRunning
            ? tables > 0 ? L["Launcher.Update.Anyway"] : L["Launcher.Update.Now"]
            : L["Launcher.Update.Again"];
        GoButton.IsEnabled = running == null;
        CancelButton.IsEnabled = running?.Step != UpdateStep.Installing;
        DownloadButton.IsVisible = problem is not (null or UpdateResult.TableRunning);
    }

    private async void OnGo(object? sender, RoutedEventArgs e)
    {
        if (model == null || running != null) return;
        problem = null;
        running = (UpdateStep.Downloading, 0);
        Localize();
        try
        {
            problem = await model.UpdateAsync(tables, (step, percent) => Dispatcher.UIThread.Post(() =>
            {
                if (running == null) return;
                running = (step, percent);
                Refresh();
            }), closed.Token);
        }
        catch (OperationCanceledException)
        {
            return; // the window is closed
        }

        if (problem == UpdateResult.Installing) return; // quitting
        if (problem == UpdateResult.TableRunning) tables = await model.Controller.LiveTablesAsync() ?? 1;
        running = null;
        Localize();
    }

    private void OnDownload(object? sender, RoutedEventArgs e) => model?.OpenDownloadPage();
    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
