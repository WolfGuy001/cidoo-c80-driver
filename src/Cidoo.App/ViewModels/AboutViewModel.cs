using Cidoo.App.Services;

namespace Cidoo.App.ViewModels;

public sealed class AboutViewModel : PageViewModel
{
    public AboutViewModel(DeviceService device) : base(device)
    {
    }

    public override string Title => "About";
    public override string Subtitle => "Offline native driver for the CIDOO C80 keyboard.";
    public override string Glyph => "\uE946";

    public string Version => typeof(AboutViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public string Description =>
        "This app talks to the CIDOO C80 directly over USB HID (vendor collection 0xFF1B / 0x91) using raw Win32 calls — " +
        "no browser, no internet connection and no kernel driver. Everything is configured locally and verified by reading the " +
        "value back from the keyboard.";

    public string Disclaimer =>
        "Unofficial community project. Not affiliated with or endorsed by CIDOO / Witmod. Protocol information was obtained " +
        "by analysing the public web configurator and observing HID traffic on hardware we own, for interoperability.";
}
