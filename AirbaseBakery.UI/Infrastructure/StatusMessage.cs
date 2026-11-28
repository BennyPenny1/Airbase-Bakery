using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>One-shot confirmation / error banners shown after a redirect (rendered by _StatusMessage).</summary>
public static class StatusMessage
{
    public const string SuccessKey = "StatusSuccess";
    public const string ErrorKey = "StatusError";

    public static void Success(this ITempDataDictionary tempData, string message) => tempData[SuccessKey] = message;
    public static void Error(this ITempDataDictionary tempData, string message) => tempData[ErrorKey] = message;
}
