using System.ComponentModel;
using System.Windows;
using Biomedix.Middleware.Tray.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Biomedix.Middleware.Tray.Views;

/// <summary>
/// Main dashboard window for the Biomedix Middleware Tray application
/// </summary>
public partial class MainWindow : Window
{
    private readonly ILogger<MainWindow> _logger;
    private readonly MainViewModel _viewModel;

    public MainWindow(ILogger<MainWindow> logger, MainViewModel viewModel)
    {
        InitializeComponent();
        
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));

        DataContext = _viewModel;

        // Subscribe to view model events
        _viewModel.ConfigurationRequested += OnConfigurationRequested;
        _viewModel.StatusRequested += OnStatusRequested;
        _viewModel.LogsRequested += OnLogsRequested;

        _logger.LogDebug("MainWindow initialized");
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        
        // Set window icon
        try
        {
            var iconUri = new Uri("pack://application:,,,/Resources/biomedix.ico");
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(iconUri);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not set window icon");
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Instead of closing, minimize to tray
        e.Cancel = true;
        Hide();
        
        _logger.LogDebug("MainWindow minimized to tray");
    }

    protected override void OnClosed(EventArgs e)
    {
        try
        {
            // Unsubscribe from events
            _viewModel.ConfigurationRequested -= OnConfigurationRequested;
            _viewModel.StatusRequested -= OnStatusRequested;
            _viewModel.LogsRequested -= OnLogsRequested;

            // Dispose view model
            _viewModel.Dispose();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during MainWindow cleanup");
        }

        base.OnClosed(e);
    }

    private void OnConfigurationRequested(object? sender, EventArgs e)
    {
        try
        {
            var configWindow = App.ServiceProvider.GetRequiredService<ConfigurationWindow>();
            configWindow.Owner = this;
            configWindow.ShowDialog();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error opening configuration window");
            MessageBox.Show($"Error opening configuration: {ex.Message}", 
                "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnStatusRequested(object? sender, EventArgs e)
    {
        try
        {
            var statusWindow = App.ServiceProvider.GetRequiredService<StatusWindow>();
            statusWindow.Owner = this;
            statusWindow.Show();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error opening status window");
            MessageBox.Show($"Error opening status window: {ex.Message}", 
                "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnLogsRequested(object? sender, EventArgs e)
    {
        try
        {
            var logWindow = App.ServiceProvider.GetRequiredService<LogViewerWindow>();
            logWindow.Owner = this;
            logWindow.Show();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error opening log viewer window");
            MessageBox.Show($"Error opening log viewer: {ex.Message}", 
                "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// Show the window and bring it to front
    /// </summary>
    public new void Show()
    {
        base.Show();
        
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
            
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }
}