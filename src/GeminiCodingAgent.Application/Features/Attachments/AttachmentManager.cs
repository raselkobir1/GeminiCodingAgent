using GeminiCodingAgent.Application.Common;
using GeminiCodingAgent.Application.Interfaces.FileSystem;
using GeminiCodingAgent.Application.Interfaces.Persistence;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Application.Security;
using GeminiCodingAgent.Domain.Entities;
using GeminiCodingAgent.Domain.Enums;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Application.Features.Attachments;

public sealed record AttachmentDto(Guid Id, string FileName, string Kind, string ContentType, long SizeBytes);

/// <summary>Uploads chat attachments (spec §6.1.2): text files, PNG/JPEG/WebP images and PDFs.</summary>
public sealed class AttachmentManager(
    IAttachmentRepository attachments,
    IAttachmentStorage storage,
    IUnitOfWork unitOfWork,
    PathGuard guard,
    SecretFileFilter secrets,
    IOptions<AttachmentOptions> options,
    TimeProvider time)
{
    public const int MaxFileNameLength = 200;

    private static readonly Dictionary<string, (AttachmentKind Kind, string ContentType)> BinaryTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = (AttachmentKind.Image, "image/png"),
            [".jpg"] = (AttachmentKind.Image, "image/jpeg"),
            [".jpeg"] = (AttachmentKind.Image, "image/jpeg"),
            [".webp"] = (AttachmentKind.Image, "image/webp"),
            [".pdf"] = (AttachmentKind.Pdf, "application/pdf"),
        };

    private readonly AttachmentOptions _options = options.Value;

    public async Task<AttachmentDto> UploadAsync(Guid userId, string? fileName, Stream content, CancellationToken ct)
    {
        var name = SanitizeFileName(fileName);
        if (secrets.IsSecret(name))
        {
            throw RequestValidationException.For("file", "Secret files (keys, credentials, .env) cannot be attached.");
        }

        var bytes = await ReadLimitedAsync(content, _options.MaxFileSizeBytes, ct);
        if (bytes.Length == 0)
        {
            throw RequestValidationException.For("file", "The file is empty.");
        }

        var (kind, contentType) = DetectType(name, bytes);
        var storagePath = await storage.SaveAsync(userId, bytes, ct);
        var attachment = new MessageAttachment(
            userId, name, contentType, kind, bytes.Length, TextFileDecoder.Sha256(bytes), storagePath, time.GetUtcNow().UtcDateTime);
        attachments.Add(attachment);
        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch
        {
            storage.Delete(storagePath);
            throw;
        }

        return ToDto(attachment);
    }

    /// <summary>Deletes an attachment that has not been sent yet.</summary>
    public async Task DeleteAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var attachment = await attachments.GetForUserAsync(id, userId, ct) ?? throw new NotFoundException("Attachment");
        if (attachment.MessageId is not null)
        {
            throw new ConflictException("The attachment belongs to a sent message and cannot be removed.");
        }

        attachments.Remove(attachment);
        await unitOfWork.SaveChangesAsync(ct);
        storage.Delete(attachment.StoragePath);
    }

    public static AttachmentDto ToDto(MessageAttachment a) =>
        new(a.Id, a.FileName, a.Kind.ToString().ToLowerInvariant(), a.ContentType, a.SizeBytes);

    internal (AttachmentKind Kind, string ContentType) DetectType(string fileName, byte[] bytes)
    {
        if (BinaryTypes.TryGetValue(Path.GetExtension(fileName), out var type))
        {
            if (!HasExpectedSignature(type.ContentType, bytes))
            {
                throw RequestValidationException.For("file", "The file content does not match its extension.");
            }

            return type;
        }

        if (!guard.IsReadableFileName(fileName))
        {
            throw RequestValidationException.For(
                "file", "Unsupported file type. Attach source/text files, PNG, JPEG or WebP images, or PDFs.");
        }

        if (TextFileDecoder.LooksBinary(bytes))
        {
            throw RequestValidationException.For("file", "The file looks binary, not text.");
        }

        return (AttachmentKind.Text, "text/plain");
    }

    internal static string SanitizeFileName(string? fileName)
    {
        var name = Path.GetFileName((fileName ?? string.Empty).Replace('\\', '/'));
        name = new string([.. name.Where(c => !char.IsControl(c))]).Trim();
        if (name.Length == 0)
        {
            throw RequestValidationException.For("file", "The file needs a name.");
        }

        return name.Length <= MaxFileNameLength ? name : name[^MaxFileNameLength..];
    }

    private static bool HasExpectedSignature(string contentType, byte[] b) => contentType switch
    {
        "image/png" => b.AsSpan().StartsWith((byte[])[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
        "image/jpeg" => b.AsSpan().StartsWith((byte[])[0xFF, 0xD8, 0xFF]),
        "image/webp" => b.Length >= 12 && b.AsSpan(0, 4).SequenceEqual("RIFF"u8) && b.AsSpan(8, 4).SequenceEqual("WEBP"u8),
        "application/pdf" => b.AsSpan().StartsWith("%PDF-"u8),
        _ => false,
    };

    private async Task<byte[]> ReadLimitedAsync(Stream content, long maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                throw RequestValidationException.For("file", $"The file is larger than {_options.MaxFileSizeMB} MB.");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>Text of a text attachment, for sending to the model.</summary>
    public static string DecodeText(byte[] bytes) => TextFileDecoder.Decode(bytes);

    internal static int EstimateChars(MessageAttachment a) =>
        a.Kind == AttachmentKind.Text ? (int)Math.Min(a.SizeBytes, int.MaxValue) : 2000;
}
