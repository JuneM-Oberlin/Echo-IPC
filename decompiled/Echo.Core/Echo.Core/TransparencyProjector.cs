using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Echo.Core;

public sealed class TransparencyProjector
{
    private static readonly HashSet<string> RestrictedDetailNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "name", "contentId", "localContentId", "accountId", "uploaderId",
        "fingerprintSha256", "reporter", "sighting", "sightings", "batch",
        "requestBody", "requestBodyRaw", "responseBody", "responseBodyRaw",
        "canonicalRequest", "signature", "nonce", "x", "y", "z", "customize",
        "equipment", "mainHand", "offHand",
    };

    private readonly TransparencyExposureState _exposure;

    public TransparencyProjector(TransparencyExposureState exposure)
    {
        ArgumentNullException.ThrowIfNull(exposure);
        _exposure = exposure;
    }

    public TransparencyEvent ProjectEvent(
        TransparencyEvent value,
        TransparencyDiagnosticsMode? mode = null)
    {
        var currentMode = mode ?? _exposure.Mode;
        ArgumentNullException.ThrowIfNull(value);

        var details = TransparencyRedactor.RedactJson(value.Details.GetRawText());
        if (currentMode != TransparencyDiagnosticsMode.Expanded)
        {
            details = RestrictDetails(details);
        }

        return value with { Details = details };
    }

    public TransparencyPage ProjectPage(
        TransparencyPage value,
        TransparencyDiagnosticsMode? mode = null)
    {
        var currentMode = mode ?? _exposure.Mode;
        ArgumentNullException.ThrowIfNull(value);

        return value with
        {
            Events = value.Events.Select(item => ProjectEvent(item, currentMode)).ToArray(),
        };
    }

    public TransparencySnapshot ProjectSnapshot(
        TransparencySnapshot value,
        TransparencyDiagnosticsMode? mode = null)
    {
        var currentMode = mode ?? _exposure.Mode;
        ArgumentNullException.ThrowIfNull(value);

        if (currentMode == TransparencyDiagnosticsMode.Expanded)
        {
            return value with { DiagnosticsMode = "expanded" };
        }

        return value with
        {
            DiagnosticsMode = "restricted",
            Identity = value.Identity with
            {
                UploaderId = null,
                ApiKey = RestrictCredential(value.Identity.ApiKey),
                HmacSecret = RestrictCredential(value.Identity.HmacSecret),
                SessionToken = RestrictCredential(value.Identity.SessionToken),
            },
            Reporter = null,
        };
    }

    public TransparencyCapabilities ProjectCapabilities(
        TransparencyCapabilities value,
        TransparencyDiagnosticsMode? mode = null)
    {
        var currentMode = mode ?? _exposure.Mode;
        ArgumentNullException.ThrowIfNull(value);

        return value with
        {
            DiagnosticsMode = currentMode == TransparencyDiagnosticsMode.Expanded
                ? "expanded"
                : "restricted",
        };
    }

    private static CredentialDescriptor RestrictCredential(CredentialDescriptor value) =>
        new(value.Present, null);

    private static JsonElement RestrictDetails(JsonElement details)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteRestricted(writer, details);
        }

        using var document = JsonDocument.Parse(stream.ToArray());
        return document.RootElement.Clone();
    }

    private static void WriteRestricted(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in value.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);
                    if (RestrictedDetailNames.Contains(property.Name))
                    {
                        WriteRestrictedMarker(writer);
                    }
                    else
                    {
                        WriteRestricted(writer, property.Value);
                    }
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray())
                {
                    WriteRestricted(writer, item);
                }
                writer.WriteEndArray();
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }

    private static void WriteRestrictedMarker(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteBoolean("restricted", true);
        writer.WriteEndObject();
    }
}
