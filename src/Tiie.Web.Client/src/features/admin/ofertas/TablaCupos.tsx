import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { api, datos } from '@/api/cliente';
import type { components } from '@/api/esquema';
import { Alerta, RegionAnuncios } from '@/components/ui/Alerta';
import { Boton } from '@/components/ui/Boton';
import { Campo } from '@/components/ui/Campo';
import { Cargando } from '@/components/ui/Encabezado';
import { Insignia, type TonoInsignia } from '@/components/ui/Insignia';
import { celda, celdaEncabezado, ErrorPanel, TablaDesplazable } from '@/features/admin/comun/Componentes';
import { clavesAdmin } from '@/features/admin/comun/useCatalogosAdmin';
import { esFechaIso, formatearFechaCorta, hoyLocal, sumarDias } from '@/lib/fechas';

type CupoAdmin = components['schemas']['CupoAdmin'];
type AjusteCupo = components['schemas']['AjusteCupo'];
type MotivoCierre = NonNullable<CupoAdmin['motivoCierre']>;

/** Qué cerró el cupo; el texto dice el motivo y el color solo acompaña. */
const MOTIVOS: Record<MotivoCierre, { texto: string; tono: TonoInsignia }> = {
  Personal: { texto: 'Cerrado a mano', tono: 'aviso' },
  Bloqueo: { texto: 'Por bloqueo', tono: 'neutro' },
  FueraDePlantilla: { texto: 'Fuera de la plantilla', tono: 'neutro' },
};

/** Solo lo que decidió el personal se devuelve a la plantilla; un bloqueo o la plantilla se cambian en su página. */
const tieneAjusteManual = (cupo: CupoAdmin) =>
  cupo.motivoCierre === 'Personal' || cupo.capacidadManual || cupo.aperturaManual;

/**
 * Cupos generados de una oferta en un rango; el supervisor ajusta capacidad o los cierra (RF-14) y puede devolver a la
 * plantilla lo que ajustó a mano (RN-04).
 */
export function TablaCupos({ ofertaId, editable }: { ofertaId: number; editable: boolean }) {
  const hoy = hoyLocal();
  const [desde, setDesde] = useState(hoy);
  const [hasta, setHasta] = useState(() => sumarDias(hoy, 6));
  const rangoValido = esFechaIso(desde) && esFechaIso(hasta) && desde <= hasta;
  const cliente = useQueryClient();

  const cupos = useQuery({
    queryKey: clavesAdmin.cupos(ofertaId, desde, hasta),
    queryFn: async () =>
      datos(
        await api.GET('/api/admin/ofertas/{ofertaId}/cupos', {
          params: { path: { ofertaId }, query: { desde, hasta } },
        }),
      ),
    enabled: rangoValido,
  });

  const ajustar = useMutation({
    mutationFn: async ({ cupo, ajuste }: { cupo: CupoAdmin; ajuste: AjusteCupo }) =>
      datos(
        await api.PATCH('/api/admin/cupos/{cupoId}', {
          params: { path: { cupoId: cupo.cupoId } },
          body: ajuste,
        }),
      ),
    onSuccess: () => cliente.invalidateQueries({ queryKey: ['admin', 'cupos', ofertaId] }),
  });

  const restablecer = useMutation({
    mutationFn: async (cupo: CupoAdmin) =>
      datos(
        await api.POST('/api/admin/cupos/{cupoId}/restablecimiento', {
          params: { path: { cupoId: cupo.cupoId } },
          body: { version: cupo.version },
        }),
      ),
    onSuccess: () => cliente.invalidateQueries({ queryKey: ['admin', 'cupos', ofertaId] }),
  });

  const descripcion = (cupo: CupoAdmin) => `${formatearFechaCorta(cupo.fecha)} ${cupo.hora}`;

  return (
    <div className="flex flex-col gap-4">
      <h2 className="text-lg font-semibold">Cupos</h2>
      <div className="grid max-w-md grid-cols-2 gap-3">
        <Campo etiqueta="Desde" type="date" value={desde} onChange={(e) => setDesde(e.target.value)} />
        <Campo
          etiqueta="Hasta"
          type="date"
          value={hasta}
          error={rangoValido || !esFechaIso(hasta) ? undefined : 'Debe ser igual o posterior a «Desde».'}
          onChange={(e) => setHasta(e.target.value)}
        />
      </div>

      <RegionAnuncios>
        {ajustar.isSuccess && (
          <Alerta tono="exito">Cupo del {descripcion(ajustar.variables.cupo)} guardado.</Alerta>
        )}
        {restablecer.isSuccess && (
          <Alerta tono="exito">
            El cupo del {descripcion(restablecer.variables)} volvió a la plantilla.
          </Alerta>
        )}
        {(ajustar.isError || restablecer.isError) && (
          <ErrorPanel
            error={ajustar.error ?? restablecer.error}
            alRecargar={() => {
              ajustar.reset();
              restablecer.reset();
              void cupos.refetch();
            }}
          />
        )}
      </RegionAnuncios>

      {rangoValido && cupos.isPending && <Cargando texto="Cargando cupos…" />}
      {cupos.isError && <ErrorPanel error={cupos.error} />}
      {cupos.data?.length === 0 && <p className="text-slate-700">No hay cupos en esas fechas.</p>}
      {cupos.data?.some((c) => c.cerrado || c.capacidadManual || c.aperturaManual) && (
        <p className="max-w-3xl text-sm text-slate-700">
          «Cerrado a mano», «Abierto a mano» y «Capacidad manual» son ajustes del personal: la plantilla no
          los cambia hasta que uses «Volver a la plantilla». Un cupo «Por bloqueo» se abre al quitar el
          bloqueo y uno «Fuera de la plantilla», si su hora vuelve a la plantilla.
        </p>
      )}
      {cupos.data && cupos.data.length > 0 && (
        <TablaDesplazable etiqueta="Cupos de la oferta">
          <thead>
            <tr>
              <th scope="col" className={celdaEncabezado}>
                Fecha y hora
              </th>
              <th scope="col" className={celdaEncabezado}>
                Ocupados
              </th>
              <th scope="col" className={celdaEncabezado}>
                Capacidad
              </th>
              <th scope="col" className={celdaEncabezado}>
                Cerrado
              </th>
              {editable && (
                <th scope="col" className={celdaEncabezado}>
                  <span className="sr-only">Acciones</span>
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {cupos.data.map((cupo) => (
              <FilaCupo
                key={`${cupo.cupoId}-${cupo.version}`}
                cupo={cupo}
                editable={editable}
                // Un día pasado ya no cambia (la API lo rechaza): su capacidad cuenta en el reporte de ocupación.
                modificable={cupo.fecha >= hoy}
                // Una acción a la vez: si no, la que sigue en curso dejaría de mostrar su avance y su error.
                enEspera={ajustar.isPending || restablecer.isPending}
                ocupado={ajustar.isPending && ajustar.variables.cupo.cupoId === cupo.cupoId}
                restableciendo={restablecer.isPending && restablecer.variables.cupoId === cupo.cupoId}
                alGuardar={(ajuste) => {
                  restablecer.reset();
                  ajustar.mutate({ cupo, ajuste });
                }}
                alRestablecer={() => {
                  ajustar.reset();
                  restablecer.mutate(cupo);
                }}
                descripcion={descripcion(cupo)}
              />
            ))}
          </tbody>
        </TablaDesplazable>
      )}
    </div>
  );
}

interface FilaCupoProps {
  cupo: CupoAdmin;
  editable: boolean;
  modificable: boolean;
  enEspera: boolean;
  ocupado: boolean;
  restableciendo: boolean;
  descripcion: string;
  alGuardar: (ajuste: AjusteCupo) => void;
  alRestablecer: () => void;
}

function FilaCupo({
  cupo,
  editable,
  modificable,
  enEspera,
  ocupado,
  restableciendo,
  descripcion,
  alGuardar,
  alRestablecer,
}: FilaCupoProps) {
  const conControles = editable && modificable;
  const [capacidad, setCapacidad] = useState(String(cupo.capacidad));
  const [cerrado, setCerrado] = useState(cupo.cerrado);
  const capacidadNueva = Number(capacidad);
  // La API pide al menos un lugar y no menos de los ocupados.
  const minimo = Math.max(1, cupo.ocupados);
  const capacidadValida = /^\d+$/.test(capacidad) && capacidadNueva >= minimo;
  const cambio = capacidadNueva !== cupo.capacidad || cerrado !== cupo.cerrado;

  return (
    <tr>
      <td className={`${celda} font-medium whitespace-nowrap`}>{descripcion}</td>
      <td className={celda}>{cupo.ocupados}</td>
      <td className={celda}>
        {conControles ? (
          <>
            <span className="flex flex-col items-start gap-1">
              <input
                type="number"
                min={minimo}
                aria-label={`Capacidad del ${descripcion}`}
                aria-invalid={capacidadValida ? undefined : true}
                className="min-h-11 w-24 rounded-lg border border-slate-400 bg-white px-2 shadow-sm"
                value={capacidad}
                onChange={(e) => setCapacidad(e.target.value)}
              />
              {cupo.capacidadManual && <Insignia tono="aviso">Capacidad manual</Insignia>}
            </span>
            {!capacidadValida && <p className="text-xs font-medium text-red-800">Mínimo {minimo}.</p>}
          </>
        ) : (
          <span className="flex flex-col items-start gap-1">
            {cupo.capacidad}
            {cupo.capacidadManual && <Insignia tono="aviso">Capacidad manual</Insignia>}
          </span>
        )}
      </td>
      <td className={celda}>
        <span className="flex flex-col items-start gap-2">
          {conControles ? (
            <input
              type="checkbox"
              aria-label={`Cerrar el ${descripcion}`}
              className="size-5 accent-guinda-700"
              checked={cerrado}
              onChange={(e) => setCerrado(e.target.checked)}
            />
          ) : cupo.cerrado ? (
            'Sí'
          ) : (
            'No'
          )}
          {cupo.motivoCierre && (
            <Insignia tono={MOTIVOS[cupo.motivoCierre].tono}>{MOTIVOS[cupo.motivoCierre].texto}</Insignia>
          )}
          {cupo.aperturaManual && <Insignia tono="aviso">Abierto a mano</Insignia>}
        </span>
      </td>
      {editable && !modificable && (
        <td className={celda}>
          <span className="text-sm text-slate-600">Día pasado</span>
        </td>
      )}
      {conControles && (
        <td className={celda}>
          <div className="flex flex-col items-start gap-1">
            <Boton
              variante="secundario"
              disabled={!cambio || !capacidadValida || enEspera}
              ocupado={ocupado}
              textoOcupado="Guardando…"
              aria-label={`Guardar el cupo del ${descripcion}`}
              onClick={() =>
                alGuardar({
                  capacidad: capacidadNueva !== cupo.capacidad ? capacidadNueva : null,
                  cerrado: cerrado !== cupo.cerrado ? cerrado : null,
                  version: cupo.version,
                })
              }
            >
              Guardar
            </Boton>
            {tieneAjusteManual(cupo) && (
              <Boton
                variante="enlace"
                disabled={enEspera}
                ocupado={restableciendo}
                textoOcupado="Restableciendo…"
                aria-label={`Volver a la plantilla el cupo del ${descripcion}`}
                onClick={alRestablecer}
              >
                Volver a la plantilla
              </Boton>
            )}
          </div>
        </td>
      )}
    </tr>
  );
}
