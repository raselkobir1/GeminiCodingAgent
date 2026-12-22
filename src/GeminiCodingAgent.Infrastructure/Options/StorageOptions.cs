namespace GeminiCodingAgent.Infrastructure.Options;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>
    /// Where the app keeps local data. Empty means the OS default:
    /// %LOCALAPPDATA%\GeminiCodingAgent on Windows, ~/Library/Application Support/GeminiCodingAgent on macOS.
    /// </summary>
    public string DataRoot { get; set; } = string.Empty;

    public string ResolveDataRoot()
    {
        var root = string.IsNullOrWhiteSpace(DataRoot)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
                "GeminiCodingAgent")
            : DataRoot;
        return Path.GetFullPath(root);
    }
}
