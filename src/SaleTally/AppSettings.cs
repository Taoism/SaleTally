using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SaleTally;

/// <summary>Settings of this Windows user. Keys are encrypted by Windows, so the file is useless elsewhere.</summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "System";
    /// <summary>Two-letter country of the seller; starts as the country Windows is set to.</summary>
    public string? Country { get; set; }
    /// <summary>eBay site by country code; null for the usual one of the country.</summary>
    public string? Site { get; set; }
    /// <summary>Null for the language of the country.</summary>
    public string? Language { get; set; }
    public string? Region { get; set; }
    public string? Zip { get; set; }
    public bool Business { get; set; }
    public bool VatRegistered { get; set; }
    public string? EbayAppId { get; set; }
    public string? EbayCertIdProtected { get; set; }
    public string? ZipTaxKeyProtected { get; set; }
    public string? CategoryVersion { get; set; }
    public DateTimeOffset CategoriesChecked { get; set; }
    public DateTimeOffset TaxesChecked { get; set; }
    public DateTimeOffset VatChecked { get; set; }
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool Maximized { get; set; }

    /// <summary>Where settings and updated data live; SALETALLY_DATA points tests somewhere else.</summary>
    public static string Folder { get; } = Environment.GetEnvironmentVariable("SALETALLY_DATA") is { Length: > 0 } custom
        ? custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SaleTally");

    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            return File.Exists(FilePath) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return new();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // settings are a convenience; the calculator works without them
        }
    }

    public static string? Protect(string? text) => string.IsNullOrWhiteSpace(text)
        ? null
        : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text.Trim()), null, DataProtectionScope.CurrentUser));

    public static string? Unprotect(string? text)
    {
        try
        {
            return string.IsNullOrEmpty(text)
                ? null
                : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(text), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
