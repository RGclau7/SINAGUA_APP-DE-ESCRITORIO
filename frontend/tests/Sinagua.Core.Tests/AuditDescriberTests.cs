using Sinagua.Core.Audit;

namespace Sinagua.Core.Tests;

public class AuditDescriberTests
{
    private static AuditEntry Entry(string action, string? data, string? who = "Ana López", string? entity = "users", string? entityId = null) => new()
    {
        Id = 1,
        CreatedAt = "2026-10-02T15:00:00Z",
        Action = action,
        Label = action,
        Category = "usuarios",
        Entity = entity,
        EntityId = entityId,
        UserName = who,
        DataJson = data,
    };

    [Fact]
    public void New_user_is_told_in_plain_words()
    {
        var d = AuditDescriber.Describe(Entry("user.created", """{"name":"Pedro Pérez","role":"cobrador","email":"pedro@x.mx"}"""));

        Assert.Equal("Ana López registró a Pedro Pérez como cobrador.", d.Sentence);
        Assert.Equal(AuditKind.Created, d.Kind);
        Assert.Contains("Entrará con el correo pedro@x.mx.", d.Notes);
    }

    [Fact]
    public void Changes_show_before_and_after_with_friendly_names()
    {
        var d = AuditDescriber.Describe(Entry("user.updated", """
            {"name":"Pedro Pérez","changes":{"phone":{"from":"4151112233","to":"4159998877"},
             "role":{"from":"cobrador","to":"administrador"},"maternal_surname":{"from":null,"to":"Ruiz"},"password_changed":true}}
            """));

        Assert.Equal("Ana López cambió los datos de Pedro Pérez.", d.Sentence);
        Assert.Equal(
            [
                new AuditChange("Teléfono", "415 111 2233", "415 999 8877"),
                new AuditChange("Rol", "Cobrador", "Administrador"),
                new AuditChange("Apellido materno", "(vacío)", "Ruiz"),
                new AuditChange("Contraseña", "—", "Se cambió"),
            ],
            d.Changes);
    }

    [Fact]
    public void Target_name_falls_back_to_users_on_this_device()
    {
        var id = Guid.NewGuid().ToString();
        var d = AuditDescriber.Describe(Entry("user.deactivated", "{}", entityId: id), x => x == id ? "Rosa Hernández" : null);

        Assert.Equal("Ana López desactivó la cuenta de Rosa Hernández.", d.Sentence);
        Assert.Equal(AuditKind.Disabled, d.Kind);
    }

    [Theory]
    [InlineData("auth.login", null, "Ana López entró al sistema.")]
    [InlineData("auth.logout", null, "Ana López salió del sistema.")]
    [InlineData("auth.failed", """{"attempt":3}""", "Alguien intentó entrar a la cuenta de Ana López con una contraseña equivocada.")]
    [InlineData("auth.locked", """{"until":"2026-10-02T15:15:00Z"}""", "La cuenta de Ana López se bloqueó 15 minutos por demasiados intentos fallidos.")]
    [InlineData("device.registered", """{"name":"Caja 1","receipt_prefix":"E01"}""", "Ana López registró el equipo «Caja 1».")]
    [InlineData("community.created", """{"name":"El Salto","admin_name":"Felipe Ramírez"}""", "Se registró la comunidad «El Salto».")]
    public void Every_action_has_a_simple_sentence(string action, string? data, string expected)
    {
        Assert.Equal(expected, AuditDescriber.Describe(Entry(action, data)).Sentence);
    }

    [Fact]
    public void Void_shows_the_reason_and_that_nothing_was_deleted()
    {
        var d = AuditDescriber.Describe(Entry("movement.voided", """{"reason":"Recibo duplicado"}""", entity: "pagos"));

        Assert.Equal("Ana López anuló un cobro.", d.Sentence);
        Assert.Equal(AuditKind.Voided, d.Kind);
        Assert.Equal(["Motivo: «Recibo duplicado».", "El movimiento no se borró: queda guardado como anulado."], d.Notes);
    }

    [Fact]
    public void Sentences_never_show_codes_or_ids()
    {
        var id = Guid.NewGuid().ToString();
        foreach (var action in new[] { "auth.login", "user.created", "user.updated", "user.activated", "user.deactivated", "sync.accepted", "sync.rejected", "movement.voided" })
        {
            var d = AuditDescriber.Describe(Entry(action, """{"code":"conflict","message":"Otro equipo lo cambió antes."}""", entityId: id));
            Assert.DoesNotContain(id, d.Sentence);
            Assert.DoesNotContain(".", d.Sentence.TrimEnd('.').Replace("«", "").Replace("»", ""));
            Assert.DoesNotContain("conflict", d.Sentence + string.Join(" ", d.Notes));
        }
    }

    [Fact]
    public void Friendly_dates()
    {
        var now = new DateTimeOffset(2026, 10, 2, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 10, 2)));

        Assert.Equal("Hoy 10:32", FriendlyDate.Short(now.AddMinutes(-88), now));
        Assert.Equal("Ayer 18:05", FriendlyDate.Short(now.AddHours(-18).AddMinutes(5), now));
        Assert.Equal("Lunes 09:00", FriendlyDate.Short(new DateTimeOffset(2026, 9, 28, 9, 0, 0, now.Offset), now));
        Assert.Equal("1 sept, 09:00", FriendlyDate.Short(new DateTimeOffset(2026, 9, 1, 9, 0, 0, now.Offset), now));
        Assert.Equal("Hoy a las 10:32 · viernes 2 de octubre de 2026", FriendlyDate.Long(now.AddMinutes(-88), now));
    }
}
