using Avalonia.Headless.XUnit;
using Sinagua.Core.Auth;
using Sinagua.Core.Comunidad;
using Sinagua.Core.Padron;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

/// <summary>Guía de primera vez y estado de pago en Registro.</summary>
public class GuideTests
{
    private static readonly UserSession Admin = new(Guid.NewGuid(), "Ana López", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);

    private static readonly UserSession Cobrador = Admin with { Panel = Panels.Cobrador, Roles = [Panels.Cobrador] };

    private static async Task SeedAjustesAsync(TestDb db, bool configured)
    {
        await using var ctx = db.CreateDbContext();
        var a = new LocalAjustes { Id = Admin.CommunityId!.Value, DiasPago = [1, 2, 3, 4, 5] };
        if (configured)
        {
            a.Paquetes = [.. Paquete.Defaults().Select(p => p with { CuotaCents = 15000 })];
        }

        ctx.Ajustes.Add(a);
        await ctx.SaveChangesAsync();
    }

    [AvaloniaFact]
    public async Task Admin_without_payment_rules_must_set_them_first()
    {
        using var db = new TestDb();
        await SeedAjustesAsync(db, configured: false);
        var guide = new GuideViewModel(ShellViewModel.ModulesFor(Panels.Admin), new AjustesDirectory(db), Admin, PreferencesStore.InMemory());
        string? asked = null;
        guide.NavigationRequested += (_, key) => asked = key;

        await guide.StartAsync();

        Assert.Equal(GuidePhase.Setup, guide.Phase);
        Assert.Equal(ModuleViewModel.CuotasKey, asked);

        // Al guardar las cuotas, empieza el recorrido.
        var ajustes = new AjustesDirectory(db);
        var paquetes = (await ajustes.GetAsync()).Paquetes.Select(p => p with { CuotaCents = 20000 }).ToList();
        Assert.True((await ajustes.UpdatePaquetesAsync(Admin, paquetes)).Success);
        await guide.CheckSetupAsync();
        Assert.Equal(GuidePhase.Tour, guide.Phase);
    }

    [AvaloniaFact]
    public async Task Tour_waits_for_the_click_where_the_balloon_points()
    {
        using var db = new TestDb();
        await SeedAjustesAsync(db, configured: true);
        var guide = new GuideViewModel(ShellViewModel.ModulesFor(Panels.Admin), new AjustesDirectory(db), Admin, PreferencesStore.InMemory());
        await guide.StartAsync();

        Assert.Equal(GuidePhase.Tour, guide.Phase);
        // Inicio ya está abierto al entrar: no hace falta volver a darle clic.
        Assert.Equal(ModuleViewModel.HomeKey, guide.Current.Target);
        Assert.True(guide.CanGoNext);

        guide.NextCommand.Execute(null);
        Assert.Equal(ModuleViewModel.PadronKey, guide.Current.Target);
        Assert.False(guide.CanGoNext);
        Assert.Contains("«Registro»", guide.Instruction);
        guide.OnModuleSelected(ModuleViewModel.CobranzaKey);
        Assert.False(guide.CanGoNext);
        guide.OnModuleSelected(ModuleViewModel.PadronKey);
        Assert.True(guide.CanGoNext);

        guide.NextCommand.Execute(null);
        Assert.False(guide.CanGoNext);

        // El último paso señala el botón de ayuda y no pide clic.
        Assert.Equal(GuideViewModel.HelpTarget, guide.Steps[^1].Target);
        Assert.Contains(guide.Steps, s => s.Target == GuideViewModel.BellTarget);

        guide.FinishCommand.Execute(null);
        Assert.Equal(GuidePhase.Off, guide.Phase);
    }

    [AvaloniaFact]
    public async Task Tour_is_seen_once_per_account_and_community()
    {
        using var db = new TestDb();
        await SeedAjustesAsync(db, configured: true);
        var path = Path.Combine(Path.GetTempPath(), $"prefs-{Guid.NewGuid():N}.json");
        try
        {
            var prefs = new PreferencesStore(path);
            var first = new GuideViewModel(ShellViewModel.ModulesFor(Panels.Admin), new AjustesDirectory(db), Admin, prefs);
            await first.StartAsync();
            first.FinishCommand.Execute(null);

            var again = new GuideViewModel(ShellViewModel.ModulesFor(Panels.Admin), new AjustesDirectory(db), Admin, prefs);
            await again.StartAsync();
            Assert.Equal(GuidePhase.Off, again.Phase);

            // El botón de ayuda la vuelve a abrir.
            again.RestartCommand.Execute(null);
            Assert.Equal(GuidePhase.Tour, again.Phase);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public async Task Cobrador_is_not_blocked_and_sees_only_their_tools()
    {
        using var db = new TestDb();
        await SeedAjustesAsync(db, configured: false);
        var guide = new GuideViewModel(ShellViewModel.ModulesFor(Panels.Cobrador), new AjustesDirectory(db), Cobrador, PreferencesStore.InMemory());

        await guide.StartAsync();

        Assert.Equal(GuidePhase.Tour, guide.Phase);
        // El cobrador también registra titulares; "Cómo se cobra" sigue siendo del administrador.
        Assert.Contains(guide.Steps, s => s.Target == ModuleViewModel.PadronKey);
        Assert.DoesNotContain(guide.Steps, s => s.Target == ModuleViewModel.CuotasKey);
        Assert.Contains(guide.Steps, s => s.Target == ModuleViewModel.CobranzaKey);
    }

    [AvaloniaFact]
    public async Task Registro_shows_if_each_family_is_up_to_date_or_owes()
    {
        using var db = new TestDb();
        // Cuota del mes pasado y de este mes para todas, y una multa a Torres.
        await CobranzaTests.SeedAsync(db, Admin);
        var padron = new PadronDirectory(db, new NoDebts());

        var hoy = await padron.ListFamiliasAsync(Admin);
        // Las que tienen cargos del mes pasado sin pagar ya van atrasadas; sin cargos, al día.
        Assert.All(hoy.Rows.Where(r => r.Familia.IsActive), r => Assert.Equal(r.Pago!.DebeCents > 0 ? EstadoPagoKind.Atrasada : EstadoPagoKind.AlDia, r.Pago.Kind));
        var torres = hoy.Rows.First(r => r.Familia.Name.Contains("Torres"));
        Assert.Equal(40000, torres.Pago!.DebeCents);
        Assert.Equal(2, torres.Pago.Atrasados);

        // Visto desde el mes pasado: la cuota de ese mes todavía está a tiempo.
        var mesPasado = await padron.ListFamiliasAsync(Admin, today: DateTime.Today.AddMonths(-1));
        var otra = mesPasado.Rows.First(r => r.Familia.IsActive && r.Pago!.DebeCents > 0 && !r.Familia.Name.Contains("Torres"));
        Assert.Equal(EstadoPagoKind.PorPagar, otra.Pago!.Kind);
        Assert.StartsWith("Por pagar", otra.Pago.Label);

        var row = new FamiliaRowViewModel(otra);
        Assert.True(row.IsPorPagar);
        Assert.False(row.IsAlDia);
    }

    [AvaloniaFact]
    public void Superadmin_guide_reaches_the_last_step()
    {
        var super = Admin with { Panel = Panels.SuperAdmin, Roles = [Panels.SuperAdmin], CommunityId = null, CommunityName = null };
        var guide = new GuideViewModel(ShellViewModel.ModulesFor(Panels.SuperAdmin), null, super, PreferencesStore.InMemory());

        guide.RestartCommand.Execute(null); // botón de ayuda
        Assert.Equal("Paso 1 de 4", guide.StepLabel);
        Assert.Equal(ModuleViewModel.CommunitiesKey, guide.Current.Target);
        Assert.Contains("Comparar comunidades", guide.Current.Text);
        Assert.True(guide.CanGoNext); // Comunidades ya está abierta

        guide.NextCommand.Execute(null);
        Assert.Equal("Paso 2 de 4", guide.StepLabel);
        Assert.Equal(ModuleViewModel.SuperAdminsKey, guide.Current.Target);
        Assert.Contains("Agregar superadministrador", guide.Current.Text);
        guide.OnModuleSelected(ModuleViewModel.SuperAdminsKey);
        guide.NextCommand.Execute(null);
        Assert.Equal("Paso 3 de 4", guide.StepLabel);
        Assert.Equal(ModuleViewModel.SuperBitacoraKey, guide.Current.Target);
        guide.OnModuleSelected(ModuleViewModel.SuperBitacoraKey);
        guide.NextCommand.Execute(null);
        Assert.Equal("Paso 4 de 4", guide.StepLabel);
        Assert.Equal(GuideViewModel.HelpTarget, guide.Current.Target);
        guide.NextCommand.Execute(null);
        Assert.Equal(GuidePhase.Off, guide.Phase);
    }
}
