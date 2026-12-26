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
const abiertoAMano = cupoAdmin({ cupoId: 905, hora: '13:00', aperturaManual: true, version: 'v-905' });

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
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(Date.UTC(2026, 10, 3, 16, 0)); // 3 nov, 09:00 en Sinaloa
  });
  afterEach(() => vi.useRealTimers());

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

  it('marca el cupo que el personal abrió aunque lo cerraban y permite devolverlo a la plantilla', async () => {
    servidor.use(...manejadores('Supervisor', () => [abierto, abiertoAMano]));
    renderizarRuta('/admin/ofertas/12');

    await screen.findByRole('table', { name: 'Cupos de la oferta' });
    expect(within(fila('13:00')).getByText('Abierto a mano')).toBeInTheDocument();
    expect(within(fila('13:00')).getByRole('button', { name: /^Volver a la plantilla/ })).toBeInTheDocument();
    expect(
      within(fila('12:00')).queryByRole('button', { name: /^Volver a la plantilla/ }),
    ).not.toBeInTheDocument();
    expect(screen.getByText(/«Abierto a mano»/)).toBeInTheDocument();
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

  it('un cupo de un día pasado se ve con sus ajustes pero ya no se cambia', async () => {
    const ayer = { ...aMano, cupoId: 899, fecha: '2026-11-02' };
    servidor.use(...manejadores('Supervisor', () => [ayer, aMano]));
    renderizarRuta('/admin/ofertas/12');

    await screen.findByRole('table', { name: 'Cupos de la oferta' });
    const filaDeAyer = screen.getByRole('row', { name: /02\/11\/2026 09:00/ });
    expect(within(filaDeAyer).getByText('Cerrado a mano')).toBeInTheDocument();
    expect(within(filaDeAyer).getByText('Capacidad manual')).toBeInTheDocument();
    expect(within(filaDeAyer).getByText('Día pasado')).toBeInTheDocument();
    // La API rechaza ajustar o restablecer un día pasado: la fila no ofrece controles.
    expect(within(filaDeAyer).queryByRole('spinbutton')).not.toBeInTheDocument();
    expect(within(filaDeAyer).queryByRole('checkbox')).not.toBeInTheDocument();
    expect(within(filaDeAyer).queryByRole('button')).not.toBeInTheDocument();
    expect(screen.getByLabelText('Capacidad del 03/11/2026 09:00')).toBeInTheDocument();
    expect(
      screen.getByRole('button', { name: 'Volver a la plantilla el cupo del 03/11/2026 09:00' }),
    ).toBeInTheDocument();
  });

  it('mientras se guarda un cupo, las demás acciones de la tabla esperan', async () => {
    let liberar = () => {};
    const espera = new Promise<void>((resolver) => {
      liberar = resolver;
    });
    const otro = cupoAdmin({ cupoId: 905, hora: '13:00', capacidad: 4, version: 'v-905' });
    servidor.use(
      ...manejadores('Supervisor', () => [aMano, otro]),
      admin.ajustarCupo(async () => {
        await espera;
        return { ...otro, capacidad: 5, capacidadManual: true, version: 'v-3' };
      }),
    );
    const { usuario } = renderizarRuta('/admin/ofertas/12');
    const capacidad = await screen.findByLabelText('Capacidad del 03/11/2026 13:00');
    await usuario.clear(capacidad);
    await usuario.type(capacidad, '5');

    await usuario.click(screen.getByRole('button', { name: 'Guardar el cupo del 03/11/2026 13:00' }));

    const volver = screen.getByRole('button', { name: 'Volver a la plantilla el cupo del 03/11/2026 09:00' });
    expect(volver).toBeDisabled();
    liberar();
    expect(await screen.findByText('Cupo del 03/11/2026 13:00 guardado.')).toBeInTheDocument();
    expect(
      screen.getByRole('button', { name: 'Volver a la plantilla el cupo del 03/11/2026 09:00' }),
    ).toBeEnabled();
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
