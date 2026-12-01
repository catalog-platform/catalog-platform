using Serilog.Core;
using Serilog.Events;

namespace Catalog.Api.Observability;

/// <summary>
/// Último enricher do pipeline: troca por máscara toda propriedade de nome sensível e limpa e-mail/telefone/token
/// de valores textuais, antes de o evento chegar a qualquer sink.
/// </summary>
public sealed class RedactingEnricher : ILogEventEnricher
{
    // Escopos do hosting: o caminho real pode conter identificadores; a rota templada já está em "operation".
    // Identificadores técnicos (hex/dígitos) que nunca devem ser alterados pela limpeza de texto.
    private static readonly HashSet<string> Preserved = new(StringComparer.Ordinal)
    {
        "traceId", "requestId", "tenantId", "userId", "releaseVersion", "operation",
    };

    private static readonly string[] Dropped = ["RequestPath", "ConnectionId"];

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        foreach (var dropped in Dropped)
        {
            logEvent.RemovePropertyIfPresent(dropped);
        }

        foreach (var property in logEvent.Properties.ToArray())
        {
            if (Preserved.Contains(property.Key))
            {
                continue;
            }

            logEvent.AddOrUpdateProperty(new LogEventProperty(property.Key, Redact(property.Key, property.Value)));
        }
    }

    internal static LogEventPropertyValue Redact(string? name, LogEventPropertyValue value)
    {
        if (Redactor.IsSensitiveName(name))
        {
            return new ScalarValue(Redactor.Mask);
        }

        switch (value)
        {
            case ScalarValue { Value: string text }:
                return new ScalarValue(Redactor.Scrub(text));
            case StructureValue structure:
                return new StructureValue(
                    structure.Properties.Select(p => new LogEventProperty(p.Name, Redact(p.Name, p.Value))),
                    structure.TypeTag);
            case DictionaryValue dictionary:
                return new DictionaryValue(dictionary.Elements.Select(e =>
                    new KeyValuePair<ScalarValue, LogEventPropertyValue>(
                        e.Key,
                        Redact(e.Key.Value as string, e.Value))));
            case SequenceValue sequence:
                return new SequenceValue(sequence.Elements.Select(e => Redact(null, e)));
            default:
                return value;
        }
    }
}
