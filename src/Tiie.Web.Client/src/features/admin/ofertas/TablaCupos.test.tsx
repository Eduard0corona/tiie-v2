import { screen, within } from '@testing-library/react';
import type { components } from '@/api/esquema';
import { admin, cupoAdmin, ofertaPrimeraVez } from '@/test/admin';
import { api, problema, sesionPersonal } from '@/test/api';
import { renderizarRuta } from '@/test/renderizar';
import { servidor } from '@/test/servidor';

type CupoAdmin = components['schemas']['CupoAdmin'];

const aMano = cupoAdmin({
  cupoId: 901,
  hora: '09:00',
  capacidad: 6,
  cerrado: true,
  motivoCierre: 'Personal',
  capacidadManual: true,
  version: 'v-901',
});
const porBloqueo = cupoAdmin({ cupoId: 902, hora: '10:00', cerrado: true, motivoCierre: 'Bloqueo' });
const fueraDePlantilla = cupoAdmin({
  cupoId: 903,
  hora: '11:00',
  cerrado: true,
  motivoCierre: 'FueraDePlantilla',
});
const abierto = cupoAdmin({ cupoId: 904, hora: '12:00' });

function manejadores(rol: 'Supervisor' | 'Capturista', cupos: () => CupoAdmin[]) {
  return [
    api.yo(() => sesionPersonal({ rol })),
    admin.oferta(ofertaPrimeraVez),
    admin.plantilla({ dias: [] }),
    admin.cupos(cupos),
  ];
}

const fila = (hora: string) => screen.getByRole('row', { name: new RegExp(`03/11/2026 ${hora}`) });

describe('Cupos de la oferta', () => {
  it('dice por qué está cerrado cada cupo y cuáles tienen ajuste manual', async () => {
    servidor.use(...manejadores('Supervisor', () => [aMano, porBloqueo, fueraDePlantilla, abierto]));
    renderizarRuta('/admin/ofertas/12');

    await screen.findByRole('table', { name: 'Cupos de la oferta' });
    expect(within(fila('09:00')).getByText('Cerrado a mano')).toBeInTheDocument();
    expect(within(fila('09:00')).getByText('Capacidad manual')).toBeInTheDocument();
    expect(within(fila('10:00')).getByText('Por bloqueo')).toBeInTheDocument();
    expect(within(fila('11:00')).getByText('Fuera de la plantilla')).toBeInTheDocument();
    expect(within(fila('12:00')).queryByText(/a mano|bloqueo|plantilla|manual/i)).not.toBeInTheDocument();
    // Solo lo que ajustó el personal se puede devolver a la plantilla.
    expect(screen.getAllByRole('button', { name: /^Volver a la plantilla/ })).toHaveLength(1);
  });

  it('devuelve un cupo a la plantilla con la versión vigente y avisa', async () => {
    let enviado: { cupoId: number; version: string | null | undefined } | undefined;
    let restablecido = false;
    servidor.use(
      ...manejadores('Supervisor', () => [
        restablecido
          ? {
              ...aMano,
              capacidad: 4,
              cerrado: false,
              motivoCierre: null,
              capacidadManual: false,
              version: 'v-2',
            }
          : aMano,
      ]),
      admin.restablecerCupo((cupoId, cuerpo) => {
        enviado = { cupoId, version: cuerpo.version };
        restablecido = true;
        return {
          ...aMano,
          capacidad: 4,
          cerrado: false,
          motivoCierre: null,
          capacidadManual: false,
          version: 'v-2',
        };
      }),
    );
    const { usuario } = renderizarRuta('/admin/ofertas/12');

    await usuario.click(
      await screen.findByRole('button', { name: 'Volver a la plantilla el cupo del 03/11/2026 09:00' }),
    );

    expect(
      await screen.findByText('El cupo del 03/11/2026 09:00 volvió a la plantilla.'),
    ).toBeInTheDocument();
    expect(enviado).toEqual({ cupoId: 901, version: 'v-901' });
    expect(await screen.findByLabelText('Capacidad del 03/11/2026 09:00')).toHaveValue(4);
    expect(within(fila('09:00')).queryByText('Cerrado a mano')).not.toBeInTheDocument();
  });

  it('si otra persona cambió el cupo, explica el conflicto', async () => {
    servidor.use(
      ...manejadores('Supervisor', () => [aMano]),
      admin.restablecerCupo(() => problema(409, 'Conflicto')),
    );
    const { usuario } = renderizarRuta('/admin/ofertas/12');

    await usuario.click(
      await screen.findByRole('button', { name: 'Volver a la plantilla el cupo del 03/11/2026 09:00' }),
    );

    expect(await screen.findByText(/Alguien más modificó este registro/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Recargar' })).toBeInTheDocument();
  });

  it('una capturista ve los motivos sin poder devolver cupos a la plantilla', async () => {
    servidor.use(...manejadores('Capturista', () => [aMano, porBloqueo]));
    renderizarRuta('/admin/ofertas/12');

    await screen.findByRole('table', { name: 'Cupos de la oferta' });
    expect(within(fila('09:00')).getByText('Cerrado a mano')).toBeInTheDocument();
    expect(within(fila('09:00')).getByText('Capacidad manual')).toBeInTheDocument();
    expect(within(fila('10:00')).getByText('Por bloqueo')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Volver a la plantilla/ })).not.toBeInTheDocument();
  });
});
