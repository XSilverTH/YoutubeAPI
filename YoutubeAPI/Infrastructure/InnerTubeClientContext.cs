namespace YoutubeAPI.Infrastructure;

internal sealed record InnerTubeClientContext(
    string ClientName,
    string ClientVersion,
    string ClientNameHeader,
    string UserAgent,
    string? DeviceMake = null,
    string? DeviceModel = null,
    string? OsName = null,
    string? OsVersion = null,
    int? AndroidSdkVersion = null,
    bool UsesWebPlayerJs = false,
    bool SupportsWebAuth = false)
{
    public static readonly InnerTubeClientContext Web = new(
        "WEB",
        "2.20260828.01.00",
        "1",
        InnerTubeSession.DefaultUserAgent,
        UsesWebPlayerJs: true,
        SupportsWebAuth: true);

    public static readonly InnerTubeClientContext VisionOs = new(
        "VISIONOS",
        "1.02",
        "101",
        "Mozilla/5.0 (Macintosh; Intel Mac OS X 15_7_3) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.0 Safari/605.1.15",
        DeviceMake: "Apple",
        DeviceModel: "RealityDevice17,1",
        OsName: "visionOS",
        OsVersion: "26.5.23O471");

    public static readonly InnerTubeClientContext AndroidVr = new(
        "ANDROID_VR",
        "1.65.10",
        "28",
        "com.google.android.apps.youtube.vr.oculus/1.65.10 (Linux; U; Android 12L; eureka-user Build/SQ3A.220605.009.A1) gzip",
        DeviceMake: "Oculus",
        DeviceModel: "Quest 3",
        OsName: "Android",
        OsVersion: "12L",
        AndroidSdkVersion: 32);

    public static readonly InnerTubeClientContext TvSamsung = new(
        "TVHTML5",
        "5.20260707",
        "7",
        "Mozilla/5.0 (SMART-TV; Linux; Tizen 2.4.0) AppleWebKit/538.1 (KHTML, like Gecko) Version/2.4.0 TV Safari/538.1",
        DeviceMake: "Samsung",
        DeviceModel: "UKS9800",
        OsName: "Tizen",
        OsVersion: "2.4.0",
        UsesWebPlayerJs: true,
        SupportsWebAuth: true);
}
