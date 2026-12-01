using System.Security.Claims;
using System.Text;
using LINDE.Api.Autenticacion;
using LINDE.Api.Contratos;
using LINDE.Api.Dominio;
using LINDE.Api.Expedientes;
using LINDE.Api.Geometria;
using LINDE.Api.Servicios;
using LINDE.Api.Validacion;

namespace LINDE.Api.Datos;

/// <summary>
/// Datos de ejemplo para desarrollo y demostraciones (seeder). Se cargan al arrancar en Development si la sección
/// "DatosEjemplo:Cargar" es true y todavía no existen. Usan los mismos servicios que la API, así que pasan por las
/// mismas validaciones y quedan en la bitácora.
///
/// Carga 4 productores (cada uno con su cuenta, contraseña Linde-2026) y 8 predios en Santa Cruz con su polígono o
/// punto, título de propiedad con archivo, documentos de la ABT e inspecciones. Si "EnviarARevision" es true,
/// además envía a revisión los predios completos y genera sus expedientes. El resultado de la capa de cobertura
/// depende del proveedor configurado (simulado o Google Earth Engine).
///
/// Todos los nombres, CI y números de título son ficticios.
/// </summary>
public static class DatosEjemplo
{
    public const string Contrasena = "Linde-2026";
    private const string Departamento = "Santa Cruz";

    private record ProductorEjemplo(string Clave, string Nombre, string Apellido, string Ci, string? Runpa, string Telefono,
        string Municipio, string Correo);

    private record DocumentoAbt(TipoDocumento Tipo, string Numero, double SuperficieHa);

    private record InspeccionEjemplo(int DiasAtras, string Tecnico, ResultadoInspeccion Resultado, string? Comentario);

    private record PredioEjemplo(string Productor, string Nombre, string Municipio, string Cultivo, double SuperficieHa,
        double DesmonteHa, string Titulo, double SuperficieTituladaHa, double Lon, double Lat, bool EsPunto = false,
        bool ConArchivoTitulo = true, string? NumeroEnArchivo = null, bool CorreccionPoligono = false,
        bool SinUbicacion = false, DocumentoAbt[]? Abt = null, InspeccionEjemplo? Inspeccion = null,
        bool Enviar = true, bool Expediente = true);

    private static readonly ProductorEjemplo[] Productores =
    [
        new("carlos", "Carlos", "Mendoza Vaca", "5823417", "RUNPA-SC-10234", "72145890", "Cuatro Cañadas", "carlos.mendoza@linde.bo"),
        new("maria", "María Fernanda", "Suárez Rojas", "6234519", "RUNPA-SC-11872", "76523481", "Pailón", "maria.suarez@linde.bo"),
        new("luis", "Luis Alberto", "Rojas Ortiz", "4987162", null, "70984512", "Okinawa Uno", "luis.rojas@linde.bo"),
        new("ana", "Ana Lucía", "Gutiérrez Paz", "7310258", "RUNPA-SC-09451", "73356209", "Montero", "ana.gutierrez@linde.bo"),
    ];

    private static readonly PredioEjemplo[] Predios =
    [
        // Completo, con una corrección del polígono (historial de versiones) y una inspección conforme.
        new("carlos", "Estancia El Paraíso", "Cuatro Cañadas", "Soya", 120, 0, "SPP-NAL-081101", 120, -62.4200, -17.4300,
            CorreccionPoligono: true,
            Inspeccion: new(20, "Ing. Roberto Salvatierra", ResultadoInspeccion.Conforme, "Linderos y cultivo verificados en campo.")),
        new("carlos", "Lote Las Palmas", "Cuatro Cañadas", "Maíz", 35, 0, "SPP-NAL-081102", 35, -62.3950, -17.4450),

        // Supera la Ley 741 (más de 50 ha y más de 20 ha de desmonte): necesita POP y Plan de Desmonte de la ABT.
        new("maria", "Agropecuaria San Miguel", "Pailón", "Soya", 300, 80, "SPP-NAL-081103", 300, -62.7600, -17.6400,
            Abt: [new(TipoDocumento.PlanOrdenamientoPredial, "POP-SCZ-0612-2023", 300), new(TipoDocumento.PlanDesmonte, "PDM-SCZ-1145-2024", 80)]),
        // El archivo del título tiene otro número: la capa de titularidad genera una alerta.
        new("maria", "Parcela Los Tajibos", "Pailón", "Sorgo", 60, 5, "SPP-NAL-081104", 60, -62.7350, -17.6550,
            NumeroEnArchivo: "SPP-NAL-081199",
            Inspeccion: new(10, "Ing. Patricia Arteaga", ResultadoInspeccion.ConObservaciones, "El número del título en el documento físico no coincide con el declarado.")),

        // Menos de 4 ha: basta un punto GPS.
        new("luis", "Granja Santa Rosa", "Okinawa Uno", "Arroz", 3, 0, "SPP-NAL-081105", 3, -62.8900, -17.2300, EsPunto: true),
        // El polígono (80 ha) supera la superficie del título (70 ha): alerta de titularidad. Sin expediente, para generarlo en la demo.
        new("luis", "Campo Nuevo Horizonte", "Okinawa Uno", "Soya", 80, 0, "SPP-NAL-081106", 70, -62.9050, -17.2500,
            Expediente: false),

        // Falta el archivo del título: queda Registrado, con requisitos pendientes.
        new("ana", "Propiedad La Esperanza", "Montero", "Caña de azúcar", 45, 0, "SPP-NAL-081107", 45, -63.2300, -17.3200,
            ConArchivoTitulo: false, Enviar: false),
        // Recién registrado: todavía no tiene polígono.
        new("ana", "Chaco Don Pedro", "Montero", "Caña de azúcar", 18, 0, "SPP-NAL-081108", 18, -63.2050, -17.3350,
            SinUbicacion: true, ConArchivoTitulo: false, Enviar: false),
    ];

    public static async Task CargarDatosEjemploAsync(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment() || !app.Configuration.GetValue<bool>("DatosEjemplo:Cargar")) return;
        var enviar = app.Configuration.GetValue("DatosEjemplo:EnviarARevision", true);

        using var alcance = app.Services.CreateScope();
        var sp = alcance.ServiceProvider;
        var log = app.Logger;

        var repoProductores = sp.GetRequiredService<IRepositorio<Productor>>();
        if (repoProductores.Listar(p => p.Ci == Productores[0].Ci).Count > 0)
        {
            log.LogInformation("Datos de ejemplo: ya estaban cargados.");
            return;
        }

        // Los servicios toman el usuario de la petición; aquí no hay petición, así que se arma una sesión de administrador.
        var accesor = sp.GetRequiredService<IHttpContextAccessor>();
        accesor.HttpContext = new DefaultHttpContext
        {
            RequestServices = sp,
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(Claims.Correo, "datos-de-ejemplo"),
                new Claim(Claims.Rol, nameof(RolUsuario.Administrador))
            ], "DatosEjemplo", Claims.Nombre, Claims.Rol))
        };

        try
        {
            var servicioProductores = sp.GetRequiredService<ServicioProductores>();
            var ids = new Dictionary<string, (int Id, string Ci)>();
            foreach (var p in Productores)
            {
                if (sp.GetRequiredService<ServicioAutenticacion>().ExisteCorreo(p.Correo))
                {
                    log.LogWarning("Datos de ejemplo: ya existe una cuenta con el correo {Correo}; no se cargan los datos.", p.Correo);
                    return;
                }
                var vista = servicioProductores.Registrar(new RegistroProductorDto(p.Nombre, p.Apellido, p.Ci, p.Runpa,
                    p.Telefono, p.Municipio, p.Correo, Contrasena));
                ids[p.Clave] = (vista.Id, p.Ci);
            }

            AgregarACapas(sp, ids);

            var predios = sp.GetRequiredService<IServicioPredios>();
            var poligonos = sp.GetRequiredService<IServicioPoligonos>();
            var documentos = sp.GetRequiredService<IServicioDocumentos>();
            var inspecciones = sp.GetRequiredService<IServicioInspecciones>();
            var creados = new List<(PredioEjemplo Datos, int Id)>();

            foreach (var e in Predios)
            {
                var (productorId, ci) = ids[e.Productor];
                var predio = predios.Crear(new PredioDto(productorId, e.Nombre, e.Municipio, e.Cultivo, e.SuperficieHa,
                    e.Titulo, e.DesmonteHa, ci, e.SuperficieTituladaHa, Departamento));
                creados.Add((e, predio.Id));

                if (!e.SinUbicacion)
                {
                    if (e.EsPunto)
                    {
                        poligonos.Registrar(predio.Id, [new Coordenada(e.Lon, e.Lat)], "Punto tomado con el GPS del celular");
                    }
                    else if (e.CorreccionPoligono)
                    {
                        poligonos.Registrar(predio.Id, Rectangulo(e.Lon - 0.0015, e.Lat, e.SuperficieHa * 0.9), "Primer trazado del predio");
                        poligonos.Registrar(predio.Id, Rectangulo(e.Lon, e.Lat, e.SuperficieHa * 0.98), "Corrección del lindero este tras la visita de campo");
                    }
                    else
                    {
                        poligonos.Registrar(predio.Id, Rectangulo(e.Lon, e.Lat, e.SuperficieHa * 0.98), "Registro del polígono");
                    }
                }

                if (e.ConArchivoTitulo)
                {
                    var titulo = documentos.Listar(predio.Id).First(d => d.Tipo == TipoDocumento.TituloPropiedad);
                    var numero = e.NumeroEnArchivo ?? e.Titulo;
                    documentos.AdjuntarArchivo(titulo.Id, $"titulo_{numero}.pdf", Pdf(
                        "TITULO EJECUTORIAL (DOCUMENTO DE EJEMPLO, SIN VALIDEZ LEGAL)",
                        $"Numero de titulo: {numero}",
                        $"Predio: {e.Nombre}",
                        $"Municipio: {e.Municipio}, {Departamento}",
                        $"Titular CI: {ci}",
                        $"Superficie: {e.SuperficieTituladaHa:0.##} ha"));
                }

                foreach (var abt in e.Abt ?? [])
                {
                    var doc = documentos.Agregar(predio.Id, new DocumentoDto(abt.Tipo, abt.Numero, null, abt.SuperficieHa));
                    var nombre = abt.Tipo == TipoDocumento.PlanOrdenamientoPredial ? "PLAN DE ORDENAMIENTO PREDIAL" : "PLAN DE DESMONTE";
                    documentos.AdjuntarArchivo(doc.Id, $"{abt.Numero}.pdf", Pdf(
                        $"{nombre} (DOCUMENTO DE EJEMPLO, SIN VALIDEZ LEGAL)",
                        $"Numero: {abt.Numero}",
                        $"Predio: {e.Nombre}",
                        $"Superficie autorizada: {abt.SuperficieHa:0.##} ha"));
                }

                if (e.Inspeccion is { } i)
                    inspecciones.Registrar(predio.Id, new InspeccionDto(DateOnly.FromDateTime(DateTime.Today.AddDays(-i.DiasAtras)),
                        i.Tecnico, i.Resultado, i.Comentario));
            }

            log.LogInformation("Datos de ejemplo: {Productores} productores y {Predios} predios cargados (contraseña {Contrasena}).",
                Productores.Length, creados.Count, Contrasena);

            if (!enviar) return;

            var validacion = sp.GetRequiredService<IServicioValidacionPredios>();
            var expedientes = sp.GetRequiredService<ServicioExpedientes>();
            foreach (var (e, id) in creados.Where(c => c.Datos.Enviar))
            {
                try
                {
                    var resultado = await validacion.EnviarARevisionAsync(id);
                    log.LogInformation("Datos de ejemplo: {Predio} quedó {Estado}.", e.Nombre, resultado.EstadoResultante);
                    if (e.Expediente && resultado.EstadoResultante is EstadoExpediente.Aprobado or EstadoExpediente.ConAlertas)
                        expedientes.Generar(id);
                }
                catch (Exception ex)
                {
                    log.LogWarning("Datos de ejemplo: no se pudo enviar {Predio} a revisión: {Mensaje}", e.Nombre, ex.Message);
                }
            }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Datos de ejemplo: la carga se detuvo por un error.");
        }
        finally
        {
            accesor.HttpContext = null;
        }
    }

    /// <summary>
    /// Si ya hay capas del INRA o de la ABT cargadas, les agrega los títulos y autorizaciones de los predios de ejemplo
    /// para que el cruce de RF-07 los encuentre. Si no hay capas, la validación usa los documentos registrados.
    /// </summary>
    private static void AgregarACapas(IServiceProvider sp, Dictionary<string, (int Id, string Ci)> ids)
    {
        var capas = sp.GetRequiredService<IRepositorio<CapaReferencia>>();
        var elementos = sp.GetRequiredService<IRepositorio<ElementoCapa>>();

        void Agregar(TipoCapa tipo, IEnumerable<(string Codigo, string? Ci, double Ha, PredioEjemplo P, double Factor)> lista)
        {
            var capa = capas.Listar(c => c.Tipo == tipo && c.Vigente).FirstOrDefault();
            if (capa is null) return;
            foreach (var (codigo, ci, ha, p, factor) in lista)
            {
                var anillo = p.EsPunto
                    ? Rectangulo(p.Lon - 0.0005, p.Lat - 0.0005, ha)
                    : Rectangulo(p.Lon - 0.0002, p.Lat - 0.0002, p.SuperficieHa * factor);
                elementos.Agregar(new ElementoCapa
                {
                    CapaId = capa.Id,
                    Tipo = tipo,
                    Codigo = codigo,
                    TitularCi = ci,
                    SuperficieHa = ha,
                    Geometria = Geometrias.Crear(anillo)
                });
                capa.CantidadElementos++;
            }
            capas.Actualizar(capa);
        }

        Agregar(TipoCapa.TitulosInra, Predios.Where(p => !p.SinUbicacion)
            .Select(p => (p.Titulo, (string?)ids[p.Productor].Ci, p.SuperficieTituladaHa, p, 1.06)));
        Agregar(TipoCapa.AutorizacionesAbt, Predios.Where(p => p.Abt is not null)
            .Select(p => (p.Abt!.First(a => a.Tipo == TipoDocumento.PlanOrdenamientoPredial).Numero, (string?)null, p.SuperficieHa, p, 1.06)));
    }

    /// <summary>Rectángulo cerrado de unas hectáreas dado, con la esquina suroeste en (lon, lat).</summary>
    private static List<Coordenada> Rectangulo(double lon, double lat, double hectareas)
    {
        var lado = Math.Sqrt(hectareas * 10_000);
        var dLat = lado / 110_574d;
        var dLon = lado / (111_320d * Math.Cos(lat * Math.PI / 180));
        var a = new Coordenada(Math.Round(lon, 6), Math.Round(lat, 6));
        return
        [
            a,
            new Coordenada(Math.Round(lon + dLon, 6), Math.Round(lat, 6)),
            new Coordenada(Math.Round(lon + dLon, 6), Math.Round(lat + dLat, 6)),
            new Coordenada(Math.Round(lon, 6), Math.Round(lat + dLat, 6)),
            a
        ];
    }

    /// <summary>PDF de una página con texto simple (Helvetica, sin compresión), que TextoPdf puede leer.</summary>
    private static MemoryStream Pdf(params string[] lineas)
    {
        static string Escapar(string t) => t.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

        var contenido = new StringBuilder("BT /F1 12 Tf 60 780 Td 16 TL\n");
        foreach (var l in lineas) contenido.Append('(').Append(Escapar(l)).Append(") Tj T*\n");
        contenido.Append("ET");
        var flujo = Encoding.Latin1.GetBytes(contenido.ToString());

        var objetos = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            $"<< /Length {flujo.Length} >>\nstream\n{Encoding.Latin1.GetString(flujo)}\nendstream"
        };

        var pdf = new StringBuilder("%PDF-1.4\n");
        var posiciones = new List<int>();
        for (var i = 0; i < objetos.Length; i++)
        {
            posiciones.Add(Encoding.Latin1.GetByteCount(pdf.ToString()));
            pdf.Append($"{i + 1} 0 obj\n{objetos[i]}\nendobj\n");
        }
        var xref = Encoding.Latin1.GetByteCount(pdf.ToString());
        pdf.Append($"xref\n0 {objetos.Length + 1}\n0000000000 65535 f \n");
        foreach (var p in posiciones) pdf.Append($"{p:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objetos.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return new MemoryStream(Encoding.Latin1.GetBytes(pdf.ToString()));
    }
}
