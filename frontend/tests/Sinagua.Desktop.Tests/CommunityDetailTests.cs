using Avalonia.Headless.XUnit;
using Sinagua.Core.Api;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

/// <summary>Superadministrador: al darle clic a una comunidad se abre su detalle con los reportes de la app.</summary>
public class CommunityDetailTests
{
    private static readonly Guid Salto = Guid.NewGuid();
    private static readonly Guid Fuga = Guid.NewGuid();
    private static readonly Guid Presion = Guid.NewGuid();

    internal static FakeApi Api(Guid? id = null)
    {
        var community = id ?? Salto;
        var api = new FakeApi();
        var admin = new CommunityAdmin(Guid.NewGuid(), "Ana Pérez", "4151112233", "ana@salto.mx");
        api.Communities.Add(new CommunitySummary(community, "El Salto", "Guanajuato", "Dolores Hidalgo", "Camino al pozo s/n", "4150000000",
            "comite@salto.mx", true, "Barrio Alto", 3, admin));
        api.CommunityDetails[community] = new CommunityDetail(community, "El Salto", "Guanajuato", "Dolores Hidalgo", "Camino al pozo s/n",
            "4150000000", "comite@salto.mx", true, "Barrio Alto", new DateTimeOffset(2026, 10, 2, 12, 0, 0, TimeSpan.Zero), null, 3, admin,
            new CommunityPeople(1, 2, 1, 0), 42, new CommunityReportesResumen(2, 1, 0, 1));
        var now = new DateTimeOffset(2026, 11, 12, 15, 30, 0, TimeSpan.Zero);
        api.CommunityReportes[community] = [
            new ReporteApp(Fuga, "fuga", "Fuga de agua", "Se está tirando el agua en la esquina desde la mañana.", "Esquina con la tienda",
                21.15512, -100.93456, true, "recibido", CreatedAt: now, Familia: "Familia López", Domicilio: "Calle Hidalgo 10",
                UltimoMensaje: new ReporteUltimoMensaje("familia", "¿Ya vienen?", now)),
            new ReporteApp(Presion, "presion", "Falta de presión", "Casi no llega agua en la tarde.", "Calle Morelos", null, null, false,
                "resuelto", RespondidoPor: "Ana Pérez", RespondidoAt: now, CreatedAt: now.AddDays(-3), Familia: "Familia Ramírez", Domicilio: "Calle Morelos 4"),
        ];
        api.ReporteMensajes[Fuga] = [
            new ReporteMensajeApp(Guid.NewGuid(), Fuga, "familia", null, "Familia López", "¿Ya vienen?", now),
            new ReporteMensajeApp(Guid.NewGuid(), Fuga, "personal", Guid.NewGuid(), "Ana Pérez", "Vamos en una hora con la llave.", now.AddMinutes(5)),
        ];
        return api;
    }

    private static async Task<CommunitiesViewModel> Loaded(FakeApi api)
    {
        var vm = new CommunitiesViewModel(api);
        await vm.RefreshAsync();
        return vm;
    }

    [AvaloniaFact]
    public async Task Clicking_a_community_opens_its_detail_and_back_returns_to_the_table()
    {
        var vm = await Loaded(Api());
        Assert.False(vm.IsDetailOpen);

        vm.SelectedRow = vm.Communities.Single();
        await vm.Detail!.LoadAsync();

        Assert.True(vm.IsDetailOpen);
        Assert.Null(vm.SelectedRow); // se limpia para poder volver a darle clic
        var d = vm.Detail;
        Assert.Equal("El Salto", d.Name);
        Assert.Equal("Activa", d.StatusLabel);
        Assert.Equal("Dolores Hidalgo · Barrio Alto", d.Location);
        Assert.Equal("415 000 0000", d.PhoneText);
        Assert.Equal("comite@salto.mx", d.EmailText);
        Assert.Equal("Ana Pérez", d.AdminName);
        Assert.Equal(3, d.UsersCount);
        Assert.Equal(42, d.FamiliasCount);
        Assert.Equal("1 administrador · 2 cobradores · 1 pendiente de activar", d.PeopleText);
        Assert.Equal(2, d.ReportesTotal);
        Assert.Equal(1, d.ReportesRecibidos);
        Assert.Equal(1, d.ReportesResueltos);
        Assert.Equal("1 resuelto", d.ReportesResueltosText);

        d.BackCommand.Execute(null);
        Assert.False(vm.IsDetailOpen);
    }

    [AvaloniaFact]
    public async Task Shows_reports_with_filter_status_and_who_attended()
    {
        var api = Api();
        var vm = await Loaded(api);
        vm.OpenDetail(vm.Communities.Single());
        var d = vm.Detail!;
        await d.LoadAsync();

        Assert.Equal(2, d.Reportes.Count);
        Assert.Equal("2 reportes", d.ReportesStatus);
        var fuga = d.Reportes.Single(r => r.Reporte.Id == Fuga);
        Assert.Equal("Sin atender", fuga.EstadoLabel);
        Assert.True(fuga.IsRecibido);
        Assert.Equal("Familia López · Calle Hidalgo 10", fuga.Quien);
        Assert.Equal("Familia: ¿Ya vienen?", fuga.UltimoMensaje);
        Assert.Equal("Todavía nadie del comité lo atiende", fuga.Atendio);
        Assert.Equal("21.15512, -100.93456", fuga.Coordenadas);
        var presion = d.Reportes.Single(r => r.Reporte.Id == Presion);
        Assert.Equal("Resuelto", presion.EstadoLabel);
        Assert.StartsWith("Lo atendió Ana Pérez el ", presion.Atendio);

        d.IsFilterPending = true;
        await d.LoadReportesAsync();
        Assert.Equal(Fuga, Assert.Single(d.Reportes).Reporte.Id);
        Assert.Contains((Salto, "pendientes"), api.ReportesQueries);

        d.IsFilterSolved = true;
        await d.LoadReportesAsync();
        Assert.Equal(Presion, Assert.Single(d.Reportes).Reporte.Id);

        api.CommunityReportes[Salto].Clear();
        d.IsFilterAll = true;
        await d.LoadReportesAsync();
        Assert.False(d.HasReportes);
        Assert.Equal("Las familias de esta comunidad todavía no mandan reportes desde la app.", d.ReportesStatus);
    }

    [AvaloniaFact]
    public async Task Opening_a_report_loads_its_conversation_read_only()
    {
        var api = Api();
        var vm = await Loaded(api);
        vm.OpenDetail(vm.Communities.Single());
        var d = vm.Detail!;
        await d.LoadAsync();

        d.Selected = d.Reportes.Single(r => r.Reporte.Id == Fuga);
        await WaitFor(() => d.Mensajes.Count == 2 && d.FotoStatus is not "Cargando foto…");

        Assert.True(d.HasSelected);
        Assert.Equal("Familia López", d.Mensajes[0].Autor);
        Assert.False(d.Mensajes[0].IsPersonal);
        Assert.Equal("Ana Pérez (comité)", d.Mensajes[1].Autor);
        Assert.True(d.Mensajes[1].IsPersonal);
        Assert.Equal("No se pudo cargar la foto.", d.FotoStatus); // el servidor de prueba no tiene foto

        d.CloseReporteCommand.Execute(null);
        Assert.False(d.HasSelected);
        Assert.Empty(d.Mensajes);
    }

    [AvaloniaFact]
    public async Task Without_internet_says_so()
    {
        var api = Api();
        var vm = await Loaded(api);
        vm.OpenDetail(vm.Communities.Single());
        api.Offline = true;
        await vm.Detail!.LoadAsync();

        Assert.Equal("Sin conexión: para ver el detalle de la comunidad se necesita internet.", vm.Detail.Status);
        Assert.Equal("Sin conexión: no se pudieron cargar los reportes.", vm.Detail.ReportesStatus);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 50 && !condition(); i++)
        {
            await Task.Delay(20);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        Assert.True(condition());
    }
}
