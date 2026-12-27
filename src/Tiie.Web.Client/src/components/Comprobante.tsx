import { useEffect, type ReactNode } from 'react';
import { Link } from 'react-router';
import type { components } from '@/api/esquema';
import { Boton } from '@/components/ui/Boton';
import { Icono } from '@/components/ui/Icono';
import { TEXTO_ESTADO_CITA, agruparRequisitos, formatearCosto } from '@/features/publico/comun/formatos';
import { formatearFechaLarga } from '@/lib/fechas';

type DatosComprobante = components['schemas']['ComprobanteCita'];

/**
 * Comprobante de la cita como hoja para imprimir (RF-04). El navegador también puede guardarla como PDF: el título
 * de la página, con el folio, es el nombre que propone para el archivo. Los botones no se imprimen.
 */
export function Comprobante({
  cita,
  volver,
}: {
  cita: DatosComprobante;
  volver: { a: string; texto: string };
}) {
  useEffect(() => {
    const anterior = document.title;
    document.title = `Comprobante ${cita.folio}`;
    return () => {
      document.title = anterior;
    };
  }, [cita.folio]);

  return (
    <div className="min-h-dvh bg-slate-100 px-4 py-6 print:min-h-0 print:bg-white print:p-0">
      <div className="mx-auto mb-4 flex max-w-3xl flex-wrap items-center justify-between gap-3 print:hidden">
        <Link
          to={volver.a}
          className="inline-flex min-h-11 items-center gap-1.5 font-semibold text-slate-700 hover:text-guinda-800"
        >
          <Icono nombre="flechaIzquierda" className="size-4" />
          {volver.texto}
        </Link>
        <Boton onClick={() => window.print()}>
          <Icono nombre="imprimir" />
          Imprimir
        </Boton>
      </div>

      <main className="mx-auto flex max-w-3xl flex-col gap-5 rounded-2xl bg-white p-6 text-slate-900 shadow-tarjeta sm:p-10 print:max-w-none print:gap-3 print:rounded-none print:p-0 print:text-sm print:shadow-none">
        <header className="border-b-2 border-guinda-700 pb-3">
          <p className="text-sm text-slate-600">Tarjeta Inteligente de Identidad Estudiantil</p>
          <h1 className="text-2xl font-bold text-guinda-800">Comprobante de cita</h1>
        </header>

        <dl className="grid grid-cols-2 gap-x-6 gap-y-4 print:gap-y-2">
          <Dato termino="Folio">
            <span className="font-mono text-xl font-bold">{cita.folio}</span>
            {cita.folioAnterior && (
              <span className="block text-sm">Folio anterior: {cita.folioAnterior}</span>
            )}
          </Dato>
          <Dato termino="Estado">
            <span className="text-lg font-bold">{TEXTO_ESTADO_CITA[cita.estado]}</span>
          </Dato>
          <Dato termino="Fecha">
            <span className="inline-block text-lg font-bold first-letter:uppercase">
              {formatearFechaLarga(cita.fecha)}
            </span>
          </Dato>
          <Dato termino="Hora">
            <span className="text-lg font-bold">{cita.hora}</span>
          </Dato>
          <Dato termino="Sede">
            <span className="block font-semibold">{cita.modulo.nombre}</span>
            {cita.modulo.direccion}, {cita.modulo.municipio}
            {cita.modulo.horarioAtencion && (
              <span className="block">Horario: {cita.modulo.horarioAtencion}</span>
            )}
          </Dato>
          <Dato termino="Trámite">
            <span className="block font-semibold">{cita.tramite.nombre}</span>
            {formatearCosto(cita.tramite.costo)}
          </Dato>
          <Dato termino="Persona que hará el trámite">
            <span className="block font-semibold">{cita.solicitante.nombreCompleto}</span>
            <span className="font-mono text-sm">CURP {cita.solicitante.curp}</span>
          </Dato>
        </dl>

        {cita.tramite.requisitos.length > 0 && (
          <Seccion titulo="Requisitos">
            {agruparRequisitos(cita.tramite.requisitos).map((grupo) => (
              <div key={grupo.nivel}>
                <p className="font-semibold">{grupo.nivel}</p>
                <ul className="list-disc pl-5">
                  {grupo.textos.map((texto, i) => (
                    <li key={i} className="whitespace-pre-line">
                      {texto}
                    </li>
                  ))}
                </ul>
              </div>
            ))}
          </Seccion>
        )}
        {cita.tramite.notas && (
          <Seccion titulo="Notas">
            <p className="whitespace-pre-line">{cita.tramite.notas}</p>
          </Seccion>
        )}
        {cita.tramite.notasSede && (
          <Seccion titulo="Indicaciones de la sede">
            <p className="whitespace-pre-line">{cita.tramite.notasSede}</p>
          </Seccion>
        )}

        <footer className="border-t border-slate-300 pt-3 text-xs text-slate-600">
          <p>
            Presenta este comprobante y tus documentos originales. Para cancelar o reprogramar usa el enlace
            de tu correo.
          </p>
          <p>Tus datos se tratan conforme al aviso de privacidad publicado en el sitio.</p>
        </footer>
      </main>
    </div>
  );
}

function Dato({ termino, children }: { termino: string; children: ReactNode }) {
  return (
    <div>
      <dt className="text-xs font-semibold tracking-wide text-slate-600 uppercase">{termino}</dt>
      <dd>{children}</dd>
    </div>
  );
}

function Seccion({ titulo, children }: { titulo: string; children: ReactNode }) {
  return (
    <section>
      <h2 className="font-bold text-guinda-800">{titulo}</h2>
      {children}
    </section>
  );
}
