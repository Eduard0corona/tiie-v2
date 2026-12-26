import { act, screen } from '@testing-library/react';
import { detalleMiCita, publico } from '@/test/publico';
import { renderizarRuta } from '@/test/renderizar';
import { servidor } from '@/test/servidor';

vi.mock('@/components/Captcha', () => import('@/test/CaptchaSimulado'));

const aviso = { texto: 'El lunes 9 no habrá servicio en ningún módulo.', tono: 'Importante' } as const;

describe('Aviso del sitio', () => {
  it.each([
    ['la portada', '/'],
    ['el asistente para agendar', '/agendar'],
    ['Mi cita', '/mi-cita'],
    ['recuperar el enlace', '/recuperar'],
    ['recuperar el enlace, con diagonal final', '/recuperar/'],
  ])('aparece una sola vez en %s', async (_, ruta) => {
    servidor.use(
      publico.portadaConAviso(aviso),
      publico.miCita(() => detalleMiCita()),
      ...publico.catalogo(),
    );
    renderizarRuta(ruta);

    expect(await screen.findByRole('complementary', { name: 'Aviso importante' })).toHaveTextContent(
      aviso.texto,
    );
    expect(screen.getAllByRole('complementary', { name: 'Aviso importante' })).toHaveLength(1);
  });

  it('va dentro del contenido principal, para que «Ir al contenido» no lo salte', async () => {
    servidor.use(publico.portadaConAviso(aviso), ...publico.catalogo());
    renderizarRuta('/agendar');

    const franja = await screen.findByRole('complementary', { name: 'Aviso importante' });
    expect(screen.getByRole('main')).toContainElement(franja);
  });

  // Se entra primero a la portada y se espera el aviso: así la consulta ya está en caché y, si la página de destino
  // lo mostrara por error, aparecería en el mismo render en que llega el encabezado.
  it.each([
    ['el aviso de privacidad', '/aviso-de-privacidad', 'Aviso de privacidad integral'],
    ['una dirección que solo empieza como recuperar', '/recuperar-inexistente', 'Página no encontrada'],
    ['una subruta inexistente de recuperar', '/recuperar/abc', 'Página no encontrada'],
    ['una dirección que solo empieza como agendar', '/agendar-error', 'Página no encontrada'],
    ['una dirección que solo empieza como Mi cita', '/mi-cita-invalida', 'Página no encontrada'],
  ])('no aparece en %s', async (_, ruta, titulo) => {
    servidor.use(publico.portadaConAviso(aviso), ...publico.catalogo());
    const { router } = renderizarRuta('/');
    expect(await screen.findByRole('complementary', { name: 'Aviso importante' })).toBeInTheDocument();

    await act(() => router.navigate(ruta));

    expect(await screen.findByRole('heading', { level: 1, name: titulo })).toBeInTheDocument();
    expect(screen.queryByRole('complementary', { name: 'Aviso importante' })).not.toBeInTheDocument();
  });
});

describe('Botón «Agendar» del encabezado', () => {
  it('se oculta dentro del asistente', async () => {
    servidor.use(...publico.catalogo());
    renderizarRuta('/agendar');

    expect(await screen.findByRole('heading', { level: 1 })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Agendar' })).not.toBeInTheDocument();
  });

  it('se muestra en una dirección que solo empieza como agendar', async () => {
    servidor.use(...publico.catalogo());
    renderizarRuta('/agendar-error');

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Página no encontrada' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Agendar' })).toBeInTheDocument();
  });
});
