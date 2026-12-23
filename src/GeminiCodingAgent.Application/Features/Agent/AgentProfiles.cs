using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Application.Features.Agent;

/// <summary>
/// Specialised agents (Phase 7). A profile limits which tools are offered and adds instructions to the system
/// prompt; approvals and policies still apply on top.
/// </summary>
public sealed record AgentProfile(string Name, string Title, string Description, string Instructions, bool ReadOnly);

public static class AgentProfiles
{
    public const string General = "general";
    public const string Reviewer = "reviewer";
    public const string Tester = "tester";

    public static readonly IReadOnlyList<AgentProfile> All =
    [
        new(General, "General", "Reads, changes, builds and tests code.", string.Empty, ReadOnly: false),
        new(Reviewer, "Reviewer", "Reviews code and reports findings. Read-only: cannot change files or run commands.",
            """
            You are acting as a code reviewer. You cannot change files or run commands in this run.
            Review the code the user asks about: look for bugs, security problems, missing error handling, unclear code and
            deviations from the project's conventions. For each finding give the location as path:line, a severity
            (critical, major, minor, nit), what is wrong and a concrete suggestion. Say clearly when you found nothing
            significant. Do not invent problems to have something to report.
            """,
            ReadOnly: true),
        new(Tester, "Tester", "Writes and runs tests for the code you name.",
            """
            You are acting as a test engineer. Focus on tests: find the existing test projects and their conventions
            (framework, naming, helpers), add or update tests for the code the user names, then build and run them.
            Change production code only when a test reveals a real bug or the code cannot be tested otherwise, and
            explain why. Report which tests you added and the test results.
            """,
            ReadOnly: false),
    ];

    public static AgentProfile Get(string? name) =>
        All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    /// <summary>The profile name for a request, or a validation error for an unknown one.</summary>
    public static string Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return General;
        }

        var profile = All.FirstOrDefault(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw RequestValidationException.For("profile", $"Use one of: {string.Join(", ", All.Select(p => p.Name))}.");
        return profile.Name;
    }

    /// <summary>Whether a tool may be used by agents of this profile.</summary>
    public static bool Allows(this AgentProfile profile, ToolDefinition tool) =>
        !profile.ReadOnly || tool.Risk == ToolRiskLevel.Read;
}
