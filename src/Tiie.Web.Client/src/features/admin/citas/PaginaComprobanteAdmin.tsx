import { useQuery } from '@tanstack/react-query';
import { useParams } from 'react-router';
import { api, datos } from '@/api/cliente';
import { Comprobante } from '@/components/Comprobante';
import { Cargando } from '@/components/ui/Encabezado';
import { ErrorPanel } from '@/features/admin/comun/Componentes';
import { clavesAdmin } from '@/features/admin/comun/useCatalogosAdmin';

/** Comprobante que el personal imprime y entrega. Va fuera del marco del panel; la API decide el acceso. */
export function PaginaComprobanteAdmin() {
  const citaId = Number(useParams().citaId);
  const comprobante = useQuery({
    queryKey: clavesAdmin.comprobante(citaId),
    queryFn: async () =>
      datos(await api.GET('/api/admin/citas/{citaId}/comprobante', { params: { path: { citaId } } })),
  });

  if (comprobante.isPending) return <Cargando texto="Cargando el comprobante…" />;
  if (comprobante.isError) {
    return (
      <main className="mx-auto max-w-xl p-4">
        <ErrorPanel error={comprobante.error} />
      </main>
    );
  }
  return (
    <Comprobante
      cita={comprobante.data}
      volver={{ a: `/admin/citas/${citaId}`, texto: 'Volver a la cita' }}
    />
  );
}
