using ControlCenter.Core.Computer;
using ControlCenter.Core.Localization;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Presentation.Pages;

/// <summary>What a setting costs and whether it suits this computer, in words.</summary>
/// <param name="SideEffect">Empty when there is none worth knowing.</param>
/// <param name="Advice">Empty when the parts of this computer make no difference.</param>
public sealed record TweakNotes(string SideEffect, string Advice, TweakFit Fit)
{
    public string StateColor => Fit switch
    {
        TweakFit.Recommended => "Success",
        TweakFit.NotRecommended => "Warning",
        _ => "Muted"
    };

    public static TweakNotes For(TweakDefinition tweak, Localizer text, ComputerFacts? facts, Func<Phrase, string> write)
    {
        var key = $"Tweak.{tweak.Id}.SideEffect";
        var advice = facts is null ? null : TweakAdvice.For(tweak.Id, facts);
        return new TweakNotes(
            text.Contains(key) ? text.Format("SideEffect.Label", text[key]) : string.Empty,
            advice is null ? string.Empty : text.Format("Advice." + advice.Fit, write(advice.Reason)),
            advice?.Fit ?? TweakFit.Optional);
    }

    /// <summary>The parts the advice is based on, as far as Windows named them.</summary>
    public static string Basis(ComputerFacts facts, Localizer text)
    {
        var parts = new List<string?> { text[facts.IsLaptop ? "Advice.Laptop" : "Advice.Desktop"], facts.Processor?.Name };
        if (facts.Memory?.Sum(module => module.Bytes) is > 0 and var bytes)
        {
            parts.Add(text.Format("Advice.Memory", Core.Formatting.Bytes(bytes)));
        }

        parts.AddRange((facts.Graphics ?? []).Select(card => card.Name));
        return text.Format("Advice.Basis", string.Join(" · ", parts.Where(part => !string.IsNullOrWhiteSpace(part))));
    }
}
