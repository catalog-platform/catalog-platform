using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Catalog.UnitTests")]

namespace Catalog.Domain;

/// <summary>Marcador do assembly de dominio (sem dependencias). Entidades chegam a partir da S1.</summary>
public static class AssemblyMarker;
