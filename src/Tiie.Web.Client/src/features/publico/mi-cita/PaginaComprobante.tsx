import { Navigate } from 'react-router';
import { ErrorApi, mensajeDeError } from '@/api/errores';
import { Comprobante } from '@/components/Comprobante';
import { Alerta } from '@/components/ui/Alerta';
import { Cargando } from '@/components/ui/Encabezado';
import { useMiCita } from './useMiCita';

/** Comprobante de la cita de la cookie; sin ella, Mi cita explica cómo entrar. */
export function PaginaComprobante() {
  const cita = useMiCita(true);

  if (cita.error instanceof ErrorApi && cita.error.status === 401) return <Navigate to="/mi-cita" replace />;
  if (cita.isPending) return <Cargando texto="Cargando tu comprobante…" />;
  if (cita.isError) {
    return (
      <main className="mx-auto max-w-xl p-4">
        <Alerta tono="error">{mensajeDeError(cita.error)}</Alerta>
      </main>
    );
  }
  return <Comprobante cita={cita.data} volver={{ a: '/mi-cita', texto: 'Volver a mi cita' }} />;
}
