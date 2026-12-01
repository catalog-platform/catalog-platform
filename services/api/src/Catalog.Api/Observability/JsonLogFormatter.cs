using System.Globalization;
using System.Text;
using System.Text.Json;
using Serilog.Events;
using Serilog.Formatting;

namespace Catalog.Api.Observability;

/// <summary>
/// Uma linha JSON por evento com os campos do ADR: timeUtc, level, traceId, requestId, tenantId, userId,
/// releaseVersion, operation, durationMs (+ message, exception e props). Toda string passa por <see cref="Redactor"/>.
/// </summary>
public sealed class JsonLogFormatter : ITextFormatter
{
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly string[] Promoted =
        ["traceId", "requestId", "tenantId", "userId", "releaseVersion", "operation", "durationMs"];

    public void Format(LogEvent logEvent, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        ArgumentNullException.ThrowIfNull(output);

        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, WriterOptions))
        {
            json.WriteStartObject();
            json.WriteString("timeUtc", logEvent.Timestamp.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            json.WriteString("level", logEvent.Level.ToString());
            json.WriteString("message", Redactor.Scrub(logEvent.RenderMessage(CultureInfo.InvariantCulture)));

            foreach (var name in Promoted)
            {
                json.WritePropertyName(name);
                if (logEvent.Properties.TryGetValue(name, out var value))
                {
                    WriteValue(json, name, value, scrub: name is not ("traceId" or "requestId" or "tenantId" or "userId" or "releaseVersion" or "operation"));
                }
                else
                {
                    json.WriteNullValue();
                }
            }

            if (logEvent.Exception is not null)
            {
                json.WriteString("exceptionType", logEvent.Exception.GetType().FullName);
                json.WriteString("exception", Redactor.Scrub(logEvent.Exception.ToString()));
            }

            json.WriteStartObject("props");
            foreach (var (key, value) in logEvent.Properties)
            {
                if (Array.IndexOf(Promoted, key) >= 0)
                {
                    continue;
                }

                json.WritePropertyName(key);
                WriteValue(json, key, value);
            }

            json.WriteEndObject();
            json.WriteEndObject();
        }

        output.Write(Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length));
        output.Write('\n');
    }

    private static void WriteValue(Utf8JsonWriter json, string? name, LogEventPropertyValue value, bool scrub = true)
    {
        if (Redactor.IsSensitiveName(name))
        {
            json.WriteStringValue(Redactor.Mask);
            return;
        }

        switch (value)
        {
            case ScalarValue { Value: null }:
                json.WriteNullValue();
                break;
            case ScalarValue { Value: string text }:
                json.WriteStringValue(scrub ? Redactor.Scrub(text) : text);
                break;
            case ScalarValue { Value: bool flag }:
                json.WriteBooleanValue(flag);
                break;
            case ScalarValue { Value: int or long or short or byte or double or float or decimal or uint or ulong } number:
                json.WriteRawValue(Convert.ToString(number.Value, CultureInfo.InvariantCulture)!);
                break;
            case ScalarValue scalar:
                json.WriteStringValue(Redactor.Scrub(Convert.ToString(scalar.Value, CultureInfo.InvariantCulture) ?? string.Empty));
                break;
            case SequenceValue sequence:
                json.WriteStartArray();
                foreach (var element in sequence.Elements)
                {
                    WriteValue(json, null, element);
                }

                json.WriteEndArray();
                break;
            case StructureValue structure:
                json.WriteStartObject();
                foreach (var property in structure.Properties)
                {
                    json.WritePropertyName(property.Name);
                    WriteValue(json, property.Name, property.Value);
                }

                json.WriteEndObject();
                break;
            case DictionaryValue dictionary:
                json.WriteStartObject();
                foreach (var (key, element) in dictionary.Elements)
                {
                    var keyText = Convert.ToString(key.Value, CultureInfo.InvariantCulture) ?? string.Empty;
                    json.WritePropertyName(keyText);
                    WriteValue(json, keyText, element);
                }

                json.WriteEndObject();
                break;
            default:
                json.WriteStringValue(Redactor.Mask);
                break;
        }
    }
}
