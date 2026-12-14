using System;

namespace Clipard.Core.Models
{
    public enum CaptureSourceKind
    {
        Window = 0,
        Monitor = 1
    }

    public enum EncoderBackend
    {
        Auto = 0,
        Nvenc = 1,
        Amf = 2,
        QuickSync = 3,
        Software = 4
    }

    public enum EncoderVendor
    {
        Unknown = 0,
        Nvidia = 1,
        Amd = 2,
        Intel = 3,
        Microsoft = 4
    }

    public enum VideoCodec
    {
        H264 = 0,
        Hevc = 1
    }

    public enum QualityPreset
    {
        Fast = 0,
        Balanced = 1,
        High = 2,
        Ultra = 3
    }

    public enum AppPage
    {
        Home = 0,
        Library = 1,
        Settings = 2,
        About = 3
    }

    /// <summary>Colour matrix used when converting captured BGRA frames. OBS-style video setting.</summary>
    public enum ColorSpace
    {
        BT709 = 0,
        BT601 = 1
    }

    /// <summary>Limited (16-235, "Partial" in OBS) or Full (0-255) signal range.</summary>
    public enum ColorRange
    {
        Limited = 0,
        Full = 1
    }

    /// <summary>Chroma layout handed to the encoder. Both are 4:2:0 and the same byte size.</summary>
    public enum ColorFormat
    {
        NV12 = 0,
        I420 = 1
    }

    /// <summary>Resampling filter for output resolutions smaller than the capture (OBS Video setting).</summary>
    public enum DownscaleFilter
    {
        Bilinear = 0,
        Bicubic = 1,
        Lanczos = 2
    }

    /// <summary>
    /// Short sound played when a clip is saved or a recording starts.
    /// SoapBubble is value 0 on purpose: settings files saved before this
    /// setting existed have no value for it, so they fall back to the
    /// default, and the property initializer in UiSettings agrees.
    /// Order matches the Settings drop-down labels. Hard pop click was
    /// removed at the user's request, so settings written by the earlier
    /// build are shifted down by one in AppSettings.Normalize.
    /// </summary>
    public enum ClipSoundKind
    {
        SoapBubble = 0,
        BubblePopping = 1,
        DigitalQuickTone = 2,
        ConfirmationTone = 3,
        DingSmallBell = 4,
        Ding = 5,
        None = 6
    }
}
