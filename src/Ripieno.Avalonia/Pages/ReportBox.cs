using Avalonia.Controls;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// A report offered to the user: sent by mail with their own mail program, copied, saved, or taken to the page where faults
/// are told. The one box of «Controlla Ripieno…» and of the question after a sudden end. Nothing is ever sent by Ripieno.
/// </summary>
internal static class ReportBox
{
    public static async Task ShowAsync(Window? owner, string title, string text, Func<string> report, string close)
    {
        while (true)
        {
            int answer = await TouchChoice.Ask(owner, title, text, SelfCheck.Mail, SelfCheck.Copy, SelfCheck.Save, SelfCheck.OpenPage, close);
            if (answer == 0)
            {
                if (!await CopyAsync(owner, title, report())) continue;
                SystemOpen.Try(SelfCheck.MailLink);
                // Said always: with no mail program on the PC nothing opens and no error comes back
                await TouchChoice.Tell(owner, title, SelfCheck.Mailing);
            }
            else if (answer == 1)
            {
                if (await CopyAsync(owner, title, report())) await TouchChoice.Tell(owner, title, SelfCheck.Copied);
            }
            else if (answer == 2)
            {
                var (path, error) = SelfCheck.SaveReport(report());
                await TouchChoice.Tell(owner, title, path != null ? SelfCheck.Saved(path) : SelfCheck.NotSaved(error ?? ""));
            }
            else if (answer == 3)
            {
                // The report is already in hand when the page opens: only to be pasted there
                if (!await CopyAsync(owner, title, report())) continue;
                if (!SystemOpen.Try(SelfCheck.IssuesPage)) await TouchChoice.Tell(owner, title, SelfCheck.IssuesPage);
            }
            else return;
        }
    }

    /// <summary>The report on the clipboard; when that fails it is said, never «copied» (another program may hold the clipboard).</summary>
    private static async Task<bool> CopyAsync(Window? owner, string title, string text)
    {
        try
        {
            if (owner?.Clipboard is { } clipboard)
            {
                await global::Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, text);
                return true;
            }
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            AudioLoadLog.AppendError("rapporto non copiato", ex);
        }
        await TouchChoice.Tell(owner, title, SelfCheck.NotCopied);
        return false;
    }
}
