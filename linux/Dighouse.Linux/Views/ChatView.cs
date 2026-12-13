namespace Dighouse;

/// Linux: only the ways to start's colours so far (the start sheet uses them); the chat itself comes in plan 3, from
/// windows/Dighouse.App/Views/ChatView.cs.
public static class StartChoices
{
    /// A colour for each way to start, so the four are told apart at a glance.
    public static readonly Dictionary<string, string> Tints = new() { ["research"] = "clay", ["choose"] = "sky", ["place"] = "green", ["surveys"] = "amber" };
}
