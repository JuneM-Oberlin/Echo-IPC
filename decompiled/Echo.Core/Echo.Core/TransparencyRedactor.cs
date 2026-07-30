using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Echo.Core;

public sealed record CredentialDescriptor(bool Present, string? FingerprintSha256);

public static class TransparencyRedactor
{
    private static readonly HashSet<string> SecretNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "apiKey",
        "hmacSecret",
        "hmacSecretBase64",
        "sessionToken",
        "token",
        "authorization",
        "x-echo-session",
    };

    private static readonly HashSet<string> MarkerOnlySecretNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "claimCode",
        "verificationCode",
    };

    private static readonly HashSet<string> RawJsonBodyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "requestBodyRaw",
        "responseBodyRaw",
    };

    public static CredentialDescriptor DescribeCredential(string? value) =>
        value == null
            ? new CredentialDescriptor(false, null)
            : new CredentialDescriptor(true, Fingerprint(value));

    public static JsonElement RedactJson(string json, IReadOnlySet<string>? additionalSecretNames = null)
    {
        using var document = JsonDocument.Parse(json);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteElement(writer, document.RootElement, additionalSecretNames);
        }
        using var redacted = JsonDocument.Parse(stream.ToArray());
        return redacted.RootElement.Clone();
    }

    public static JsonElement RedactHeaders(IReadOnlyDictionary<string, string> headers)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var (name, value) in headers)
            {
                writer.WritePropertyName(name);
                if (SecretNames.Contains(name))
                {
                    WriteRedacted(writer, value);
                }
                else
                {
                    writer.WriteStringValue(value);
                }
            }
            writer.WriteEndObject();
        }
        using var redacted = JsonDocument.Parse(stream.ToArray());
        return redacted.RootElement.Clone();
    }

    private static bool WriteElement(Utf8JsonWriter writer, JsonElement element, IReadOnlySet<string>? additionalSecretNames)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                bool objectRedacted = false;
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);
                    bool builtInSecret = SecretNames.Contains(property.Name);
                    if (MarkerOnlySecretNames.Contains(property.Name))
                    {
                        WriteRedacted(writer, ValueForFingerprint(property.Value), includeFingerprint: false);
                        objectRedacted = true;
                    }
                    else if (builtInSecret || additionalSecretNames?.Contains(property.Name) == true)
                    {
                        WriteRedacted(writer, ValueForFingerprint(property.Value), builtInSecret);
                        objectRedacted = true;
                    }
                    else if (RawJsonBodyNames.Contains(property.Name)
                        && property.Value.ValueKind == JsonValueKind.String)
                    {
                        objectRedacted |= WriteRawJsonBody(
                            writer,
                            property.Value.GetString() ?? string.Empty,
                            additionalSecretNames);
                    }
                    else
                    {
                        objectRedacted |= WriteElement(writer, property.Value, additionalSecretNames);
                    }
                }
                writer.WriteEndObject();
                return objectRedacted;
            case JsonValueKind.Array:
                bool arrayRedacted = false;
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    arrayRedacted |= WriteElement(writer, item, additionalSecretNames);
                }
                writer.WriteEndArray();
                return arrayRedacted;
            default:
                element.WriteTo(writer);
                return false;
        }
    }

    private static bool WriteRawJsonBody(
        Utf8JsonWriter writer,
        string rawBody,
        IReadOnlySet<string>? additionalSecretNames)
    {
        try
        {
            using var document = JsonDocument.Parse(rawBody);
            using var stream = new MemoryStream();
            bool redacted;
            using (var rawWriter = new Utf8JsonWriter(stream))
            {
                redacted = WriteElement(rawWriter, document.RootElement, additionalSecretNames);
            }

            writer.WriteStringValue(redacted
                ? Encoding.UTF8.GetString(stream.ToArray())
                : rawBody);
            return redacted;
        }
        catch (JsonException)
        {
            writer.WriteStringValue(rawBody);
            return false;
        }
    }

    private static string ValueForFingerprint(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.GetRawText();

    private static void WriteRedacted(Utf8JsonWriter writer, string value, bool includeFingerprint = true)
    {
        writer.WriteStartObject();
        writer.WriteBoolean("redacted", true);
        if (includeFingerprint)
        {
            writer.WriteString("fingerprintSha256", Fingerprint(value));
        }
        writer.WriteEndObject();
    }

    private static string Fingerprint(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
