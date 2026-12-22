using System.Text;
using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Features.Agent.Tools;
using GeminiCodingAgent.Application.Features.Workspaces;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;

namespace GeminiCodingAgent.Application.Features.Agent.Files;

/// <summary>A write that has been checked and computed but not applied yet.</summary>
public sealed record PreparedWrite(
    ResolvedPath Target,
    FileChangeOperation Operation,
    string? OriginalText,
    string? OriginalSha256,
    string NewText,
    byte[] NewBytes);

public sealed record AppliedWrite(string Path, FileChangeOperation Operation, string Sha256, DiffResult Diff, Guid ChangeSetId);

/// <summary>
/// The only way the agent changes files (spec §6.3.3, §6.3.4): every path goes through <see cref="PathGuard"/>,
/// edits need the hash the model last read, encoding and line endings are kept, writes are atomic,
/// and the original content is saved first so the change can be undone.
/// </summary>
public sealed class FileEditService(
    WorkspaceManager workspaces,
    IFileSystem fileSystem,
    PathGuard guard,
    IFileChangeSetRepository changeSets,
    ISnapshotStore snapshots,
    IUnitOfWork unitOfWork,
    TimeProvider time)
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    public async Task<PreparedWrite> PrepareCreateAsync(ToolExecutionContext context, string path, string content, CancellationToken ct)
    {
        var target = await ResolveAsync(context, path, ct);
        if (fileSystem.FileExists(target.FullPath) || fileSystem.DirectoryExists(target.FullPath))
        {
            throw new ToolException($"'{target.RelativePath}' already exists. Read it and use edit_file instead.");
        }

        return Prepared(target, FileChangeOperation.Create, null, null, content, hasBom: false);
    }

    public async Task<PreparedWrite> PrepareEditAsync(
        ToolExecutionContext context, string path, string oldText, string newText, string expectedSha256, CancellationToken ct)
    {
        if (oldText.Length == 0)
        {
            throw new ToolException("old_text must not be empty. To create a file use create_file.");
        }

        var (target, text, sha, hasBom) = await ReadExistingAsync(context, path, expectedSha256, ct);
        var newline = DetectNewline(text);
        var find = AdaptNewlines(oldText, newline);
        var replace = AdaptNewlines(newText, newline);

        var count = CountOccurrences(text, find);
        if (count == 0 && find != oldText && CountOccurrences(text, oldText) > 0)
        {
            // Mixed line endings: the text as given matches.
            (find, replace) = (oldText, newText);
            count = CountOccurrences(text, find);
        }

        if (count == 0)
        {
            throw new ToolException(
                $"old_text was not found in '{target.RelativePath}'. Read the file again and copy the text exactly, including indentation.");
        }

        if (count > 1)
        {
            throw new ToolException(
                $"old_text occurs {count} times in '{target.RelativePath}'. Include more surrounding lines so it matches exactly once.");
        }

        var index = text.IndexOf(find, StringComparison.Ordinal);
        var updated = string.Concat(text.AsSpan(0, index), replace, text.AsSpan(index + find.Length));
        return Prepared(target, FileChangeOperation.Edit, text, sha, updated, hasBom);
    }

    public async Task<PreparedWrite> PrepareOverwriteAsync(
        ToolExecutionContext context, string path, string content, string expectedSha256, CancellationToken ct)
    {
        var (target, text, sha, hasBom) = await ReadExistingAsync(context, path, expectedSha256, ct);
        var newline = DetectNewline(text);
        return Prepared(target, FileChangeOperation.Overwrite, text, sha, AdaptNewlines(content, newline), hasBom);
    }

    public static ToolPreview Preview(PreparedWrite write)
    {
        var diff = TextDiff.Unified(write.OriginalText, write.NewText, write.Target.RelativePath);
        var verb = write.Operation switch
        {
            FileChangeOperation.Create => "Create",
            FileChangeOperation.Overwrite => "Overwrite (replace the whole file)",
            _ => "Edit",
        };
        return new ToolPreview($"{verb} {write.Target.RelativePath} (+{diff.Added} -{diff.Removed} lines)", diff.Unified);
    }

    /// <summary>Applies a prepared write. The file must still be exactly as it was when the write was prepared.</summary>
    public async Task<AppliedWrite> ApplyAsync(ToolExecutionContext context, PreparedWrite write, CancellationToken ct)
    {
        var full = write.Target.FullPath;
        byte[]? originalBytes = null;
        if (fileSystem.FileExists(full))
        {
            originalBytes = await fileSystem.ReadAllBytesAsync(full, ct);
        }

        var currentSha = originalBytes is null ? null : TextFileDecoder.Sha256(originalBytes);
        if (!string.Equals(currentSha, write.OriginalSha256, StringComparison.Ordinal))
        {
            throw new ToolException($"'{write.Target.RelativePath}' changed after it was read. Read it again before writing.");
        }

        var now = time.GetUtcNow().UtcDateTime;
        var changeSet = await changeSets.GetForRunAsync(context.RunId, ct);
        if (changeSet is null)
        {
            changeSet = new FileChangeSet(context.RunId, context.UserId, context.WorkspaceId, now);
            changeSets.Add(changeSet);
        }

        var change = changeSet.Changes.FirstOrDefault(c => PathGuard.PathComparer.Equals(c.Path, write.Target.RelativePath));
        if (change is null)
        {
            // Keep the original before touching the file, so the change can always be undone.
            var snapshot = originalBytes is null
                ? null
                : await snapshots.SaveAsync(changeSet.Id, Guid.CreateVersion7(), originalBytes, ct);
            change = new FileChange(changeSet.Id, write.Target.RelativePath, write.Operation, currentSha, snapshot, now);
            changeSet.Changes.Add(change);
            changeSets.AddChange(change);
            await unitOfWork.SaveChangesAsync(ct);
        }

        await fileSystem.WriteAtomicAsync(full, write.NewBytes, ct);

        // Report what is really on disk, not what was intended.
        var written = await fileSystem.ReadAllBytesAsync(full, ct);
        var afterSha = TextFileDecoder.Sha256(written);
        change.RecordWrite(afterSha, time.GetUtcNow().UtcDateTime);
        await unitOfWork.SaveChangesAsync(ct);

        var diff = TextDiff.Unified(write.OriginalText, TextFileDecoder.Decode(written), write.Target.RelativePath);
        return new AppliedWrite(write.Target.RelativePath, write.Operation, afterSha, diff, changeSet.Id);
    }

    internal static string DetectNewline(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    internal static string AdaptNewlines(string text, string newline)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        return newline == "\n" ? normalized : normalized.Replace("\n", newline, StringComparison.Ordinal);
    }

    internal static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>Decodes a file for editing. Only UTF-8 (with or without BOM) text can be edited.</summary>
    internal static (string Text, bool HasBom) DecodeForEdit(byte[] bytes, string path)
    {
        if (TextFileDecoder.LooksBinary(bytes))
        {
            throw new ToolException($"'{path}' is a binary file and cannot be edited.");
        }

        if (bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF)))
        {
            throw new ToolException($"'{path}' is UTF-16 encoded. Only UTF-8 files can be edited.");
        }

        var hasBom = bytes.AsSpan().StartsWith(Utf8Bom);
        try
        {
            return (StrictUtf8.GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0)), hasBom);
        }
        catch (DecoderFallbackException)
        {
            throw new ToolException($"'{path}' is not valid UTF-8 and cannot be edited safely.");
        }
    }

    private PreparedWrite Prepared(
        ResolvedPath target, FileChangeOperation operation, string? originalText, string? originalSha, string newText, bool hasBom)
    {
        var body = StrictUtf8.GetBytes(newText);
        var bytes = hasBom ? [.. Utf8Bom, .. body] : body;
        if (bytes.Length > guard.MaxFileSizeBytes)
        {
            throw new ToolException($"The new content of '{target.RelativePath}' is larger than the file size limit.");
        }

        return new PreparedWrite(target, operation, originalText, originalSha, newText, bytes);
    }

    private async Task<(ResolvedPath Target, string Text, string Sha, bool HasBom)> ReadExistingAsync(
        ToolExecutionContext context, string path, string expectedSha256, CancellationToken ct)
    {
        var target = await ResolveAsync(context, path, ct);
        var entry = fileSystem.GetEntry(target.FullPath);
        if (entry is null || entry.IsDirectory)
        {
            throw new ToolException($"'{target.RelativePath}' does not exist. Use create_file for new files.");
        }

        if (entry.Length > guard.MaxFileSizeBytes)
        {
            throw new ToolException($"'{target.RelativePath}' is larger than the file size limit and cannot be edited.");
        }

        var bytes = await fileSystem.ReadAllBytesAsync(target.FullPath, ct);
        var sha = TextFileDecoder.Sha256(bytes);
        if (!string.Equals(sha, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new ToolException(
                $"'{target.RelativePath}' has changed since you read it (SHA-256 mismatch). Read it again, then retry with the new sha256.");
        }

        var (text, hasBom) = DecodeForEdit(bytes, target.RelativePath);
        return (target, text, sha, hasBom);
    }

    private async Task<ResolvedPath> ResolveAsync(ToolExecutionContext context, string path, CancellationToken ct)
    {
        var workspace = await workspaces.GetOwnedAsync(context.UserId, context.WorkspaceId, ct);

        // ReadFile access: secret files, excluded folders, links and disallowed file types are refused.
        return guard.Resolve(workspace.RootPath, workspace.ExcludedDirectories, path, PathAccess.ReadFile);
    }
}
