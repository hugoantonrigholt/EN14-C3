namespace Mikos_Lab.ViewModels;

// The css files use the first names of the labels: live, dead and unsure
// (bar-live, text-dead, dot-unsure and so on). The labels are now Uninfected, Infected and Unsure,
// so this turns a label name into the name the css knows. Uninfected keeps the green, Infected the red.
// Later the css classes can be renamed and this helper can be removed.
public static class LabelCss
{
    public static string For(string? labelName) => (labelName ?? "").ToLowerInvariant() switch
    {
        "uninfected" => "live",
        "infected" => "dead",
        _ => "unsure"
    };
}