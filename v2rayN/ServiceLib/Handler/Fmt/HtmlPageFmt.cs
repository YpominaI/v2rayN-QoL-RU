namespace ServiceLib.Handler.Fmt;

public class HtmlPageFmt : BaseFmt
{
    public static bool IsHtmlPage(string strData)
    {
        var text = strData.AsSpan().TrimStart().TrimStart('\uFEFF').TrimStart();
        return text.StartsWith("<", StringComparison.Ordinal)
            && (text.Contains("<html", StringComparison.OrdinalIgnoreCase)
                || text.Contains("<!doctype html", StringComparison.OrdinalIgnoreCase)
                || text.Contains("<head", StringComparison.OrdinalIgnoreCase)
                || text.Contains("<body", StringComparison.OrdinalIgnoreCase));
    }
}
