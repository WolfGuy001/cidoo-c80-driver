using OpenCidoo.App.Infrastructure;
using OpenCidoo.App.Services;
using OpenCidoo.Core.Session;

namespace OpenCidoo.App.ViewModels;

/// <summary>Base for every page: title/glyph, busy state, status line and gated device access.</summary>
public abstract class PageViewModel : ObservableObject
{
    protected PageViewModel(DeviceService device)
    {
        Device = device;
    }

    protected DeviceService Device { get; }

    /// <summary>Stable page identifier (also accepted as a command line argument).</summary>
    public abstract string Tag { get; }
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

    /// <summary>Called when the user navigates away from this page.</summary>
    public virtual Task OnDeactivatedAsync() => Task.CompletedTask;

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
        StatusMessage = Localization.T("common.working");
        try
        {
            await Device.RunExclusiveAsync(async session =>
            {
                await action(session);
            });
            if (!IsError && StatusMessage == Localization.T("common.working"))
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
