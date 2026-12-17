namespace Gamexid.Services;

public static class ProductMatching
{
    public static double Score(string query, string candidate)
    {
        query = query.Trim().ToUpperInvariant();
        candidate = candidate.Trim().ToUpperInvariant();
        if (query.Length < 3 || candidate.Length == 0) return 0;
        if (query == candidate) return 1;
        if (query.Length >= 4 && candidate.Contains(query)) return .9;
        if (Math.Abs(query.Length - candidate.Length) > 2) return 0;
        var distancia = CalcularDistancia(query, candidate);
        var erroresPermitidos = query.Length >= 8 ? 2 : 1;
        if (distancia > erroresPermitidos) return 0;
        return 1 - (double)distancia / Math.Max(query.Length, candidate.Length);
    }

    private static int CalcularDistancia(string busqueda, string candidato)
    {
        var filaAnterior = Enumerable.Range(0, candidato.Length + 1).ToArray();
        var filaActual = new int[candidato.Length + 1];
        for (var fila = 1; fila <= busqueda.Length; fila++)
        {
            filaActual[0] = fila;
            for (var columna = 1; columna <= candidato.Length; columna++)
            {
                var costoReemplazo = busqueda[fila - 1] == candidato[columna - 1] ? 0 : 1;
                var insertar = filaActual[columna - 1] + 1;
                var eliminar = filaAnterior[columna] + 1;
                var reemplazar = filaAnterior[columna - 1] + costoReemplazo;
                filaActual[columna] = Math.Min(Math.Min(insertar, eliminar), reemplazar);
            }
            (filaAnterior, filaActual) = (filaActual, filaAnterior);
        }
        return filaAnterior[candidato.Length];
    }
}
