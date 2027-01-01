using OpenCidoo.App.Infrastructure;
using OpenCidoo.App.Services;

namespace OpenCidoo.App.ViewModels;

public sealed class AboutViewModel : PageViewModel
{
    public AboutViewModel(DeviceService device) : base(device)
    {
    }

    public override string Tag => "about";
    public override string Title => Localization.T("nav.about");
    public override string Subtitle => Localization.T("sub.about");
    public override string Glyph => "\uE946";

    public string Version => Localization.F("about.version", typeof(AboutViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");

    public string Description => Localization.T("about.description");

    public string SupportedTitle => Localization.T("about.supported_title");

    public string Supported => Localization.T("about.supported");

    public string DisclaimerTitle => Localization.T("about.disclaimer_title");

    public string Disclaimer => Localization.T("about.disclaimer");
}
