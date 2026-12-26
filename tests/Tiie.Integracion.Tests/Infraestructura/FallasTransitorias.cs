using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Tiie.Integracion.Tests.Infraestructura;

/// <summary>
/// Simula una falla transitoria de SQL Server al confirmar una transacción, para probar que una operación sobrevive
/// al reintento de <c>EnableRetryOnFailure</c>. Sin armar no hace nada.
/// </summary>
public sealed class FallasTransitorias : DbTransactionInterceptor
{
    private readonly Lock _candado = new();
    private Func<DbContext, bool>? _condicion;

    /// <summary>Fallas simuladas desde el último <see cref="Desarmar"/>.</summary>
    public int Provocadas { get; private set; }

    /// <summary>
    /// La próxima confirmación de un contexto que tenga una entidad <typeparamref name="T"/> lanza
    /// <see cref="TimeoutException"/>, que la estrategia de SQL Server reintenta.
    /// </summary>
    public void FallarUnaVezAlConfirmar<T>()
        where T : class
    {
        lock (_candado)
            _condicion = c => c.ChangeTracker.Entries<T>().Any();
    }

    public void Desarmar()
    {
        lock (_candado)
        {
            _condicion = null;
            Provocadas = 0;
        }
    }

    public override InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
    {
        Revisar(eventData);
        return result;
    }

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        Revisar(eventData);
        return ValueTask.FromResult(result);
    }

    private void Revisar(TransactionEventData eventData)
    {
        lock (_candado)
        {
            if (_condicion is null || eventData.Context is not { } contexto || !_condicion(contexto))
                return;
            _condicion = null;
            Provocadas++;
        }
        throw new TimeoutException("Falla transitoria simulada al confirmar.");
    }
}
