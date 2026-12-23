using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// The «Console originale» of a composition (20 Dec 2026, user: «nelle composizioni non facciamo vedere la console
/// originale che non ce l'ha … solo quella scelta in fase di creazione diventa la sua originale, poi se uno la sceglie
/// diversa è quella impostata a tema»). A composition has no drawn console: GrandOrgue's automatic one was offered as
/// its original and showed an empty wooden board. Its original is the look chosen in its «Aspetto» step
/// (<see cref="OrganView.Original"/>), drawn as a themed console; «Console a tema» is offered beside it only once a
/// different look has been chosen. The one owner of that rule: ScreenChoices, ConsolePage and ScreenViews ask here.
/// </summary>
public static class CompositionConsole
{
    /// <summary>The key of a composition's original console, among the main screen's choices and the screens' views.</summary>
    public const string Key = "original";

    public static string Title => L.T("Console originale");

    /// <summary>Whether the organ open is a composition.</summary>
    public static bool Is(OrganSession session) => CompositionBuilder.IsWorkOrgan(session.Loaded?.OrganPath, OrganSession.WorkFolder);

    /// <summary>
    /// The original look of the composition open, null for any other organ. A composition made before 20 Dec 2026 gets as
    /// its original the look it has now (written in the settings, saved by whoever saves them next).
    /// </summary>
    public static OrganView? OriginalOf(OrganSession session)
    {
        if (!Is(session)) return null;
        var view = session.Settings.ViewFor(session.Loaded!.OrganPath);
        if (view.Original == null)
        {
            view.Original = view.LookOnly();
            view.Themed = false;
        }
        return view.Original;
    }

    /// <summary>
    /// The view whose look the «Console» button draws: <paramref name="view"/> itself, but for a composition on its original
    /// console the original look, drawn as a themed console.
    /// </summary>
    public static OrganView ShownView(OrganSession session, OrganView view) =>
        view.Themed != true && OriginalOf(session) is { } original ? DrawnView(view, original) : view;

    /// <summary>The view the original console is drawn with: its look, the organ's own choices (stop order, screens).</summary>
    public static OrganView DrawnView(OrganView view, OrganView original)
    {
        var drawn = original.LookOnly();
        drawn.StopOrders = view.StopOrders;
        drawn.Themed = true;
        return drawn;
    }

    /// <summary>«Console a tema» is offered beside the original only when it is in use or its look differs from the original.</summary>
    public static bool OffersThemed(OrganView view) =>
        view.Original == null || view.Themed == true || !view.SameLook(view.Original);

    /// <summary>The same for the organ open: always true for an organ that is not a composition.</summary>
    public static bool OffersThemed(OrganSession session) =>
        OriginalOf(session) == null || OffersThemed(session.Settings.ViewFor(session.Loaded!.OrganPath));

    /// <summary>
    /// The «Aspetto» step of the composition page: the look it starts from (the original, when the composition has one)
    /// and what «Crea/Salva composizione» writes - the look chosen becomes the original and the main console.
    /// </summary>
    public static OrganView StepStart(OrganView? saved) => saved?.Original?.LookOnly() ?? saved?.LookOnly() ?? new OrganView();

    /// <summary>The organ's view after the «Aspetto» step: the chosen look as its original and as the main console; its themed look kept.</summary>
    public static OrganView AfterStep(OrganView? saved, OrganView chosen)
    {
        var view = saved ?? chosen.LookOnly();
        view.Original = chosen.LookOnly();
        view.Themed = false;
        view.MainConsole = Key;
        return view;
    }
}
