namespace MauiTestApp;

public partial class MainPage : ContentPage
{
    private IDispatcherTimer? _timer;

    public MainPage()
    {
        InitializeComponent();
        UpdateDateTime();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        UpdateDateTime();

        if (_timer is null)
        {
            _timer = Dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += OnTimerTick;
        }

        _timer.Start();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _timer?.Stop();
    }

    private void OnTimerTick(object? sender, EventArgs e) => UpdateDateTime();

    private void UpdateDateTime()
    {
        var now = DateTime.Now;
        ClockLabel.Text = now.ToString("HH:mm:ss");
        DateLabel.Text = now.ToString("dddd, MMMM d, yyyy");
    }

    protected override bool OnBackButtonPressed()
    {

        return true;
    }
}