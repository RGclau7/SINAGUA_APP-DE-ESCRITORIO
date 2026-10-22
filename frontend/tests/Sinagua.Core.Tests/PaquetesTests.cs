using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Auth;
using Sinagua.Core.Comunidad;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Padron;

namespace Sinagua.Core.Tests;

/// <summary>Paquetes de casa: la comunidad los define, una casa cabe en su paquete y paga una sola cuota.</summary>
public sealed class PaquetesTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly UserSession _admin = new(Guid.NewGuid(), "Admin", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);
    private readonly PadronDirectory _padron;
    private readonly CuotasDirectory _cuotas;
    private readonly AjustesDirectory _ajustes;

    public PaquetesTests()
    {
        _padron = new PadronDirectory(_db, new CargoDebts(_db));
        _cuotas = new CuotasDirectory(_db);
        _ajustes = new AjustesDirectory(_db);
        using var db = _db.CreateDbContext();
        db.Ajustes.Add(new LocalAjustes { Id = _admin.CommunityId!.Value, CuotaCents = 15000 });
        db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private Task<PadronResult> RegisterAsync(string address, string given, string? paquete = null, bool confirm = false)
        => _padron.RegisterFamilyAsync(_admin, new FamilyRegistration(null, address, null, null, null, new HabitanteForm(given, given, null, null), confirm, PaqueteId: paquete));

    private async Task<LocalVivienda> ViviendaAsync(string address)
    {
        await using var db = _db.CreateDbContext();
        return await db.Set<LocalVivienda>().AsNoTracking().SingleAsync(v => v.Address == address);
    }

    [Fact]
    public void A_community_without_packages_gets_the_three_defaults()
    {
        var list = new LocalAjustes().Paquetes;

        Assert.Equal([1, 2, 3], list.Select(p => p.Familias));
        Assert.All(list, p => Assert.Null(p.CuotaCents));
        Assert.Equal("p1", Paquete.Default(list)!.Id);
    }

    [Fact]
    public async Task New_houses_get_the_smallest_package_and_cannot_hold_more_families_than_it_allows()
    {
        Assert.True((await RegisterAsync("Calle Uno 1", "Ana")).Success);
        Assert.Equal("p1", (await ViviendaAsync("Calle Uno 1")).PaqueteId);

        var second = await RegisterAsync("Calle Uno 1", "Beto", confirm: true);
        Assert.False(second.Success);
        Assert.Contains("tiene el Paquete 1, que permite hasta 1 familia(s)", second.Error);

        // Cambiando el paquete de la casa en el mismo paso sí cabe.
        Assert.True((await RegisterAsync("Calle Uno 1", "Beto", "p2", confirm: true)).Success);
        Assert.Equal("p2", (await ViviendaAsync("Calle Uno 1")).PaqueteId);
        Assert.Equal("Elija un paquete de la lista.", (await RegisterAsync("Calle Dos 2", "Cata", "no-existe")).Error);
    }

    [Fact]
    public async Task A_house_cannot_drop_to_a_package_that_does_not_fit_its_families()
    {
        await RegisterAsync("Calle Uno 1", "Ana", "p2");
        await RegisterAsync("Calle Uno 1", "Beto", "p2", confirm: true);
        var id = (await ViviendaAsync("Calle Uno 1")).Id;

        var result = await _padron.UpdateViviendaAsync(_admin, id, "Calle Uno 1", null, null, "p1");

        Assert.Contains("viven 2 familias y ese paquete solo permite 1", result.Error);
    }

    [Fact]
    public async Task Houses_with_a_package_pay_one_cuota_to_the_first_family_by_name_and_the_packages_cuota_wins_over_the_normal_one()
    {
        // Calle Uno: paquete 2 ($250); Calle Dos: paquete 1 ($150).
        Assert.True((await _ajustes.UpdatePaquetesAsync(_admin, [new("p1", "Individual", 1, 15000), new("p2", "Doble", 2, 25000), new("p3", "Triple", 3, 30000)])).Success);
        await RegisterAsync("Calle Uno 1", "Zoila", "p2");
        await RegisterAsync("Calle Uno 1", "Ana", "p2", confirm: true);
        await RegisterAsync("Calle Dos 2", "Cata");

        var today = DateTime.Today;
        var generated = await _cuotas.AssignMonthAsync(_admin, today.Year, today.Month, "150");

        Assert.True(generated.Success, generated.Error);
        Assert.Contains("Se generaron 2 cargo(s)", generated.Notice);
        await using var db = _db.CreateDbContext();
        var cargos = await db.Set<LocalCargo>().ToListAsync();
        var familias = await db.Set<LocalFamilia>().ToDictionaryAsync(f => f.Id);
        Assert.Equal(["Ana", "Cata"], cargos.Select(c => familias[c.FamiliaId].Name).Order());
        Assert.Equal([15000, 25000], cargos.Select(c => c.AmountCents).Order());

        // Repetir no duplica ni cobra a la otra familia de la casa.
        Assert.False((await _cuotas.GenerateAsync(_admin, today.Year, today.Month)).Success);
    }

    [Fact]
    public async Task Special_cuota_of_the_titular_family_wins_over_the_package()
    {
        Assert.True((await _ajustes.UpdatePaquetesAsync(_admin, [new("p1", "Individual", 1, 20000), new("p2", "Doble", 2, 28000)])).Success);
        await _padron.RegisterFamilyAsync(_admin, new FamilyRegistration(null, "Calle Uno 1", null, null, null, new HabitanteForm("Ana", "López", null, null), CuotaEspecial: "300"));

        var today = DateTime.Today;
        await _cuotas.AssignMonthAsync(_admin, today.Year, today.Month, "150");

        await using var db = _db.CreateDbContext();
        Assert.Equal(30000, (await db.Set<LocalCargo>().SingleAsync()).AmountCents);
    }

    [Fact]
    public async Task Packages_are_validated_and_one_in_use_cannot_be_removed()
    {
        await RegisterAsync("Calle Uno 1", "Ana"); // p1

        Assert.Equal("Debe haber al menos un paquete activo.", (await _ajustes.UpdatePaquetesAsync(_admin, [new("p1", "Individual", 1, null, false)])).Error);
        Assert.Equal("Las familias del paquete van de 1 a 10.", (await _ajustes.UpdatePaquetesAsync(_admin, [new("p1", "Individual", 11, null)])).Error);
        Assert.Equal("Escriba el nombre del paquete.", (await _ajustes.UpdatePaquetesAsync(_admin, [new("p1", " ", 1, null)])).Error);
        Assert.Equal("Ponga la cuota al mes de «Individual».", (await _ajustes.UpdatePaquetesAsync(_admin, [new("p1", "Individual", 1, null)])).Error);
        Assert.Contains("no puede quitarse", (await _ajustes.UpdatePaquetesAsync(_admin, [new("p2", "Doble", 2, 20000)])).Error);
        Assert.True((await _ajustes.UpdatePaquetesAsync(_admin, [new("p1", "Individual", 1, 18000), new("p9", "Nuevo", 4, 25000)])).Success);
        Assert.Equal(["Individual", "Nuevo"], (await _ajustes.GetAsync()).Paquetes.Select(p => p.Name));
    }
}
