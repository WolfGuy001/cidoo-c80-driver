using Cidoo.App.Infrastructure;
using Cidoo.App.Services;
using Cidoo.Core.Session;

namespace Cidoo.App.ViewModels;

/// <summary>Base for every page: title/glyph, busy state, status line and gated device access.</summary>
public abstract class PageViewModel : ObservableObject
{
    protected PageViewModel(DeviceService device)
    {
        Device = device;
    }

    protected DeviceService Device { get; }

    public abstract string Title { get; }
    public abstract string Subtitle { get; }
    public abstract string Glyph { get; }

    private string _statusMessage = string.Empty;
    public string StatusMessage
    {
        get => _statusMessage;
        protected set => SetProperty(ref _statusMessage, value);
    }

    private bool _isError;
    public bool IsError
    {
        get => _isError;
        protected set => SetProperty(ref _isError, value);
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        protected set => SetProperty(ref _isBusy, value);
    }

    public virtual Task OnActivatedAsync() => Task.CompletedTask;

    protected void SetStatus(string message, bool error = false)
    {
        IsError = error;
        StatusMessage = message;
    }

    protected async Task RunAsync(Func<DeviceSession, Task> action)
    {
        if (IsBusy)
            return;
        IsBusy = true;
        IsError = false;
        StatusMessage = "Working…";
        try
        {
            await Device.RunExclusiveAsync(async session =>
            {
                await action(session);
            });
            if (!IsError && StatusMessage == "Working…")
                StatusMessage = string.Empty;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            IsError = true;
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
