using Tiie.Migracion.Plan;

namespace Tiie.Migracion.Tests;

/// <summary>Limpieza de textos de 2016 antes de escribirlos en la versión 2.</summary>
public sealed class NormalizacionTests
{
    // Requisitos tal como los guarda Tramite.Requisitos en la base de 2016.
    private const string RequisitosHtml = """
        <p class="lead">
            Requisitos:
        </p>
        <p class="lead">
            <u>NIVEL MEDIO SUPERIOR Y SUPERIOR:</u>
        </p>
        <ul>
            <li>Constancia de estudios reciente del ciclo actual emitida por la escuela (No Kardex).</li>
            <li>Presentar tu TIIE con datos legibles y sin daño.</li>
        </ul>
        <p>
            <br style="color: rgb(51, 51, 51);">
        </p>
        <p class="lead">
            <u>NIVEL BÁSICO (PREESCOLAR, PRIMARIA Y SECUNDARIA):</u>
        </p>
        <ul>
            <li>Boleta de calificaciones del ciclo escolar actual.</li>
        </ul>
        """;

    [Fact]
    public void El_html_de_los_requisitos_queda_con_una_linea_por_parrafo_y_por_elemento_de_lista() =>
        Normalizacion.TextoDeHtml(RequisitosHtml).ShouldBe("""
            Requisitos:
            NIVEL MEDIO SUPERIOR Y SUPERIOR:
            - Constancia de estudios reciente del ciclo actual emitida por la escuela (No Kardex).
            - Presentar tu TIIE con datos legibles y sin daño.

            NIVEL BÁSICO (PREESCOLAR, PRIMARIA Y SECUNDARIA):
            - Boleta de calificaciones del ciclo escolar actual.
            """.ReplaceLineEndings("\n"));

    [Fact]
    public void Un_salto_dentro_de_un_elemento_de_lista_no_parte_la_lista() =>
        Normalizacion.TextoDeHtml("<ul><li>Boleta del ciclo cursado.<br><br>\"No es válida para cambio de institución\"</li><li>Constancia.</li></ul><p>Fin</p>")
            .ShouldBe("- Boleta del ciclo cursado.\n\"No es válida para cambio de institución\"\n- Constancia.\n\nFin");

    [Fact]
    public void Los_parrafos_y_saltos_de_las_notas_quedan_en_lineas_y_las_entidades_se_decodifican() =>
        Normalizacion.TextoDeHtml("\n<p>Verifique el tr&aacute;mite.</p>\n\n<p>Primera&nbsp;l&iacute;nea<br>Segunda &amp; &uacute;ltima</p>")
            .ShouldBe("Verifique el trámite.\nPrimera línea\nSegunda & última");

    [Fact]
    public void Un_texto_sin_etiquetas_conserva_sus_lineas_y_solo_limpia_espacios() =>
        Normalizacion.TextoDeHtml("Acta de nacimiento\r\n\r\n   CURP   impresa  \r\nSi a < b, igual").ShouldBe("Acta de nacimiento\nCURP impresa\nSi a < b, igual");

    [Fact]
    public void El_texto_pegado_de_Word_no_deja_estilos_scripts_ni_comentarios() =>
        Normalizacion.TextoDeHtml("""
            <!--[if gte mso 9]><xml><w:WordDocument><w:View>Normal</w:View></w:WordDocument></xml><![endif]-->
            <STYLE type="text/css">
            p.MsoNormal { margin: 0cm; }
            </STYLE>
            <script>alert(1)</script>
            <p class="MsoNormal">Llega 10 minutos antes.</p>
            <!-- comentario
            de varias líneas -->
            """).ShouldBe("Llega 10 minutos antes.");

    [Fact]
    public void Las_entidades_se_decodifican_aunque_el_texto_no_tenga_etiquetas() =>
        Normalizacion.TextoDeHtml("Acta de nacimiento&nbsp;original\nCURP de la secci&oacute;n &amp; INE").ShouldBe("Acta de nacimiento original\nCURP de la sección & INE");

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("<p><br></p>\n<ul><li> </li></ul>")]
    public void Un_texto_sin_contenido_queda_vacio(string? texto) =>
        Normalizacion.TextoDeHtml(texto).ShouldBeNull();
}
