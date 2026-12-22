using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Features.Agent.Files;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Application.Features.Agent.Tools;

/// <summary>
/// The file tools, implemented in-process (spec §8.2). Every path goes through PathGuard via the
/// workspace managers and <see cref="FileEditService"/>.
/// </summary>
public sealed class WorkspaceToolProvider(WorkspaceFileManager files, FileEditService edits) : IToolProvider
{
    public const int ReadFileDefaultLines = 500;
    private const int MaxSearchResults = 100;

    private static readonly IReadOnlyList<ToolDefinition> Definitions =
    [
        new("get_workspace_structure",
            "Shows the folder tree of the workspace (or of one folder). Build folders and secret files are hidden.",
            ToolRiskLevel.Read,
            [
                new("path", "string", "Folder relative to the workspace root. Empty or omitted for the root.", Required: false),
                new("depth", "integer", "How many levels to show, 1-6. Default 3.", Required: false),
            ]),
        new("list_files",
            "Lists the files and folders directly inside one folder, optionally filtered by a glob such as *.cs.",
            ToolRiskLevel.Read,
            [
                new("path", "string", "Folder relative to the workspace root. Empty or omitted for the root.", Required: false),
                new("glob", "string", "Optional file name filter, for example *.cs or *Controller.cs.", Required: false),
            ]),
        new("search_code",
            "Searches file contents. Returns path:line:column and the matching line.",
            ToolRiskLevel.Read,
            [
                new("query", "string", "Text to find (or a .NET regular expression if regex is true)."),
                new("regex", "boolean", "Treat query as a regular expression. Default false.", Required: false),
                new("case_sensitive", "boolean", "Match case. Default false.", Required: false),
                new("path", "string", "Only search inside this folder.", Required: false),
                new("glob", "string", "Only search files matching this glob, for example *.cs or src/**/*.ts.", Required: false),
            ]),
        new("read_file",
            $"Reads a text file. Without a range it returns the first {ReadFileDefaultLines} lines. The result includes the file's sha256, which edit_file and write_file need.",
            ToolRiskLevel.Read,
            [
                new("path", "string", "File path relative to the workspace root."),
                new("start_line", "integer", "First line to read (1-based).", Required: false),
                new("end_line", "integer", "Last line to read (inclusive).", Required: false),
            ]),
        new("create_file",
            "Creates a new text file (fails if it exists). Missing folders are created. Needs the user's approval.",
            ToolRiskLevel.Write,
            [
                new("path", "string", "New file path relative to the workspace root."),
                new("content", "string", "The full content of the new file."),
            ]),
        new("edit_file",
            "Replaces one exact piece of text in a file. old_text must occur exactly once: include enough surrounding lines. Needs the user's approval.",
            ToolRiskLevel.Write,
            [
                new("path", "string", "File path relative to the workspace root."),
                new("old_text", "string", "The exact text to replace, copied from read_file output (including indentation)."),
                new("new_text", "string", "The replacement text."),
                new("expected_sha256", "string", "The sha256 returned by the last read_file of this file."),
            ]),
        new("write_file",
            "Replaces the whole content of an existing file. Use only when most of the file changes; prefer edit_file. Needs the user's approval.",
            ToolRiskLevel.Overwrite,
            [
                new("path", "string", "File path relative to the workspace root."),
                new("content", "string", "The complete new content."),
                new("expected_sha256", "string", "The sha256 returned by the last read_file of this file."),
            ]),
    ];

    public IReadOnlyList<ToolDefinition> GetTools() => Definitions;

    public async Task<ToolPreview> PreviewAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken ct)
    {
        var args = invocation.Arguments;
        return invocation.Name switch
        {
            "create_file" or "edit_file" or "write_file" => FileEditService.Preview(await PrepareAsync(invocation, context, ct)),
            _ => new ToolPreview($"{invocation.Name} {args.OptionalString("path") ?? string.Empty}".Trim(), null),
        };
    }

    public async Task<ToolResult> ExecuteAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken ct)
    {
        var args = invocation.Arguments;
        switch (invocation.Name)
        {
            case "get_workspace_structure":
                return await StructureAsync(context, args.OptionalString("path"), args.OptionalInt("depth") ?? 3, ct);
            case "list_files":
                return await ListAsync(context, args.OptionalString("path"), args.OptionalString("glob"), ct);
            case "search_code":
                return await SearchAsync(context, args, ct);
            case "read_file":
                return await ReadAsync(context, args, ct);
            case "create_file" or "edit_file" or "write_file":
                var applied = await edits.ApplyAsync(context, await PrepareAsync(invocation, context, ct), ct);
                return WriteResult(applied);
            default:
                throw new ToolException($"Unknown tool '{invocation.Name}'.");
        }
    }

    private Task<PreparedWrite> PrepareAsync(ToolInvocation invocation, ToolExecutionContext context, CancellationToken ct)
    {
        var args = invocation.Arguments;
        var path = args.RequireString("path");
        return invocation.Name switch
        {
            "create_file" => edits.PrepareCreateAsync(context, path, args.RequireString("content"), ct),
            "edit_file" => edits.PrepareEditAsync(
                context, path, args.RequireString("old_text"), args.RequireString("new_text"), args.RequireString("expected_sha256"), ct),
            _ => edits.PrepareOverwriteAsync(context, path, args.RequireString("content"), args.RequireString("expected_sha256"), ct),
        };
    }

    private static ToolResult WriteResult(AppliedWrite applied)
    {
        var verb = applied.Operation switch
        {
            FileChangeOperation.Create => "Created",
            FileChangeOperation.Overwrite => "Overwrote",
            _ => "Edited",
        };
        var output = $"{verb} {applied.Path} (+{applied.Diff.Added} -{applied.Diff.Removed} lines). New sha256: {applied.Sha256}";
        return new ToolResult(output, new JsonObject
        {
            ["path"] = applied.Path,
            ["sha256"] = applied.Sha256,
            ["diff"] = applied.Diff.Unified,
            ["added"] = applied.Diff.Added,
            ["removed"] = applied.Diff.Removed,
            ["changeSetId"] = applied.ChangeSetId.ToString(),
        });
    }

    private async Task<ToolResult> StructureAsync(ToolExecutionContext context, string? path, int depth, CancellationToken ct)
    {
        var tree = await files.GetStructureAsync(context.UserId, context.WorkspaceId, path, depth, ct);
        var text = new StringBuilder();
        text.Append(string.IsNullOrEmpty(tree.Root.Path) ? "." : tree.Root.Path).Append('/').Append('\n');
        AppendTree(text, tree.Root.Children ?? [], 1);
        if (tree.Truncated)
        {
            text.Append("[tree truncated: too many entries; ask for a subfolder]\n");
        }

        return new ToolResult(text.ToString());
    }

    private static void AppendTree(StringBuilder text, IReadOnlyList<TreeNodeDto> nodes, int level)
    {
        foreach (var node in nodes)
        {
            text.Append(' ', level * 2).Append(node.Name);
            if (node.Type == "directory")
            {
                text.Append('/');
                if (node.Children is null)
                {
                    text.Append(" ...");
                }
            }

            text.Append('\n');
            if (node.Children is not null)
            {
                AppendTree(text, node.Children, level + 1);
            }
        }
    }

    private async Task<ToolResult> ListAsync(ToolExecutionContext context, string? path, string? glob, CancellationToken ct)
    {
        var tree = await files.GetStructureAsync(context.UserId, context.WorkspaceId, path, 1, ct);
        var filter = string.IsNullOrWhiteSpace(glob) ? null : WorkspaceFileManager.GlobToRegex(glob.Trim());
        var lines = (tree.Root.Children ?? [])
            .Where(n => n.Type == "directory" || filter is null || filter.IsMatch(n.Name))
            .Select(n => n.Type == "directory"
                ? $"{n.Path}/"
                : $"{n.Path} ({(n.Size ?? 0).ToString("N0", CultureInfo.InvariantCulture)} bytes{(n.Readable ? string.Empty : ", cannot be read")})")
            .ToList();
        return new ToolResult(lines.Count == 0 ? "(no matching entries)" : string.Join('\n', lines));
    }

    private async Task<ToolResult> SearchAsync(ToolExecutionContext context, JsonObject args, CancellationToken ct)
    {
        var request = new WorkspaceSearchRequest(
            args.RequireString("query"),
            args.OptionalBool("regex"),
            args.OptionalBool("case_sensitive"),
            args.OptionalString("path"),
            args.OptionalString("glob"),
            MaxSearchResults);
        var result = await files.SearchAsync(context.UserId, context.WorkspaceId, request, ct);
        var text = new StringBuilder();
        foreach (var m in result.Matches)
        {
            text.Append(m.Path).Append(':').Append(m.Line).Append(':').Append(m.Column).Append(": ").Append(m.Text.Trim()).Append('\n');
        }

        text.Append(result.Matches.Count == 0 ? "No matches." : $"{result.Matches.Count} match(es) in {result.FilesSearched} files searched.");
        if (result.Truncated)
        {
            text.Append(" [result limit reached; narrow the search]");
        }

        if (result.TimedOut)
        {
            text.Append(" [search timed out; narrow it with path or glob]");
        }

        return new ToolResult(text.ToString());
    }

    private async Task<ToolResult> ReadAsync(ToolExecutionContext context, JsonObject args, CancellationToken ct)
    {
        var start = args.OptionalInt("start_line");
        var end = args.OptionalInt("end_line");
        if (start is null && end is null)
        {
            (start, end) = (1, ReadFileDefaultLines);
        }

        var file = await files.ReadFileAsync(context.UserId, context.WorkspaceId, args.RequireString("path"), start, end, ct);
        var header = $"File: {file.Path} | lines {file.StartLine}-{file.EndLine} of {file.TotalLines} | sha256: {file.Sha256}";
        var more = file.EndLine < file.TotalLines
            ? $"\n[more lines follow: call read_file with start_line={file.EndLine + 1}]"
            : string.Empty;
        return new ToolResult($"{header}\n<file_content>\n{file.Content}\n</file_content>{more}", new JsonObject
        {
            ["path"] = file.Path,
            ["sha256"] = file.Sha256,
            ["totalLines"] = file.TotalLines,
        });
    }
}
