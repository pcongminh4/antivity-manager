using System.Collections.Specialized;
using System.Drawing;
using System.Windows;
using AntigravityAccountManager.App.ViewModels;
using Forms = System.Windows.Forms;

namespace AntigravityAccountManager.App.Composition;

/// <summary>
/// Manages the Windows System Tray icon and dynamic right-click Quick Switch menu.
/// </summary>
public sealed class TrayIconManager : IDisposable
{
    private readonly Window _mainWindow;
    private readonly MainWindowViewModel _viewModel;
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Icon _trayIcon;
    private bool _allowExit;
    private bool _shownTrayHint;

    public TrayIconManager(Window mainWindow, MainWindowViewModel viewModel)
    {
        _mainWindow = mainWindow;
        _viewModel = viewModel;
        _trayIcon = LoadAppIcon();

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _trayIcon,
            Text = "Antigravity Account Manager",
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => RestoreMainWindow();
        _viewModel.Accounts.CollectionChanged += OnAccountsChanged;
        _viewModel.LanguageChanged += OnLanguageChanged;

        RebuildContextMenu();

        _mainWindow.StateChanged += OnWindowStateChanged;
        _mainWindow.Closing += OnWindowClosing;
    }

    public void RestoreMainWindow()
    {
        _mainWindow.Dispatcher.Invoke(() =>
        {
            _mainWindow.Show();
            _mainWindow.WindowState = WindowState.Normal;
            _mainWindow.Activate();
        });
    }

    public void ExitApplication()
    {
        _allowExit = true;
        _mainWindow.Dispatcher.Invoke(() =>
        {
            _notifyIcon.Visible = false;
            System.Windows.Application.Current.Shutdown();
        });
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            HideToTray();
        }
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowExit)
        {
            return;
        }

        e.Cancel = true;
        HideToTray();
    }

    private void HideToTray()
    {
        _mainWindow.Hide();
        if (!_shownTrayHint)
        {
            _shownTrayHint = true;
            _notifyIcon.ShowBalloonTip(
                2500,
                "Antigravity Account Manager",
                _viewModel.Strings.TrayHint,
                Forms.ToolTipIcon.Info);
        }
    }

    private void OnAccountsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        _mainWindow.Dispatcher.Invoke(RebuildContextMenu);

    private void OnLanguageChanged(object? sender, EventArgs e) =>
        _mainWindow.Dispatcher.Invoke(RebuildContextMenu);

    private void RebuildContextMenu()
    {
        var s = _viewModel.Strings;
        var menu = new Forms.ContextMenuStrip();

        var openItem = new Forms.ToolStripMenuItem(s.TrayOpen);
        openItem.Font = new Font(openItem.Font, System.Drawing.FontStyle.Bold);
        openItem.Click += (_, _) => RestoreMainWindow();
        menu.Items.Add(openItem);

        menu.Items.Add(new Forms.ToolStripSeparator());

        var switchHeader = new Forms.ToolStripMenuItem($"{s.TrayQuickSwitch} ({_viewModel.SelectedClientName})")
        {
            Enabled = false
        };
        menu.Items.Add(switchHeader);

        var nextAccountItem = new Forms.ToolStripMenuItem(s.TraySwitchNext);
        nextAccountItem.Click += (_, _) => _mainWindow.Dispatcher.Invoke(async () =>
        {
            await _viewModel.SwitchToNextAccountAsync();
            RebuildContextMenu();
            _notifyIcon.ShowBalloonTip(3000, s.TabSwitch, _viewModel.SwitchOutcomeSummary, Forms.ToolTipIcon.Info);
        });
        menu.Items.Add(nextAccountItem);

        menu.Items.Add(new Forms.ToolStripSeparator());

        if (_viewModel.Accounts.Count == 0)
        {
            menu.Items.Add(new Forms.ToolStripMenuItem(s.TrayNoAccounts) { Enabled = false });
        }
        else
        {
            foreach (var account in _viewModel.Accounts)
            {
                var acc = account;
                var prefix = acc.IsActive ? "✓ " : "   ";
                var label = $"{prefix}#{acc.SortOrder} {acc.DisplayName} ({acc.ExpectedAccountId})";
                var item = new Forms.ToolStripMenuItem(label);
                item.Click += (_, _) =>
                {
                    _mainWindow.Dispatcher.Invoke(async () =>
                    {
                        _viewModel.SelectedAccount = acc;
                        await _viewModel.SwitchToSelectedAccountAsync();
                        RebuildContextMenu();
                        _notifyIcon.ShowBalloonTip(3000, s.TabSwitch, _viewModel.SwitchOutcomeSummary, Forms.ToolTipIcon.Info);
                    });
                };
                menu.Items.Add(item);
            }
        }

        menu.Items.Add(new Forms.ToolStripSeparator());

        var preflightItem = new Forms.ToolStripMenuItem(s.TrayPreflight);
        preflightItem.Click += (_, _) => _mainWindow.Dispatcher.Invoke(async () =>
        {
            await _viewModel.RunPreflightAsync();
            RebuildContextMenu();
        });
        menu.Items.Add(preflightItem);

        var exitItem = new Forms.ToolStripMenuItem(s.TrayExit);
        exitItem.Click += (_, _) => ExitApplication();
        menu.Items.Add(exitItem);

        var oldMenu = _notifyIcon.ContextMenuStrip;
        _notifyIcon.ContextMenuStrip = menu;
        oldMenu?.Dispose();
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            if (!string.IsNullOrEmpty(Environment.ProcessPath))
            {
                var extracted = Icon.ExtractAssociatedIcon(Environment.ProcessPath);
                if (extracted is not null)
                {
                    return extracted;
                }
            }
        }
        catch
        {
            // Fallback below
        }

        return (Icon)SystemIcons.Application.Clone();
    }

    public void Dispose()
    {
        _viewModel.Accounts.CollectionChanged -= OnAccountsChanged;
        _viewModel.LanguageChanged -= OnLanguageChanged;
        _mainWindow.StateChanged -= OnWindowStateChanged;
        _mainWindow.Closing -= OnWindowClosing;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        _trayIcon.Dispose();
    }
}
