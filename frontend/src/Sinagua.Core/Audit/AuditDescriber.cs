using System.Globalization;
using System.Text.Json;

namespace Sinagua.Core.Audit;

/// <summary>Tipo visual de una acción (ícono y color en la pantalla).</summary>
public enum AuditKind
{
    Access,
    Created,
    Changed,
    Disabled,
    Voided,
    Warning,
    Sent,
}

/// <summary>Un cambio en palabras: "Teléfono: 415 111 2233 → 415 999 8877".</summary>
public record AuditChange(string Field, string Before, string After);

/// <summary>Un registro de la bitácora contado en lenguaje sencillo.</summary>
public record AuditDescription(string Sentence, AuditKind Kind, IReadOnlyList<AuditChange> Changes, IReadOnlyList<string> Notes);

/// <summary>
/// Convierte cada registro de la bitácora en frases que cualquier persona entiende, sin nombres
/// técnicos, identificadores ni códigos (esos quedan en "Detalles técnicos").
/// </summary>
public static class AuditDescriber
{
    private static readonly IReadOnlyDictionary<string, string> FieldNames = new Dictionary<string, string>
    {
        ["given_names"] = "Nombre(s)",
        ["paternal_surname"] = "Apellido paterno",
        ["maternal_surname"] = "Apellido materno",
        ["phone"] = "Teléfono",
        ["address"] = "Dirección",
        ["email"] = "Correo",
        ["role"] = "Rol",
        ["name"] = "Nombre",
        ["neighborhood"] = "Barrio o colonia",
        ["reference"] = "Referencia",
        ["vivienda"] = "Domicilio",
        ["head"] = "Titular",
        ["familia"] = "Familia",
        ["amount_cents"] = "Monto",
        ["valid_from"] = "Vigente desde",
        ["note"] = "Nota",
        ["description"] = "Descripción",
        ["is_active"] = "En uso",
    };

    private static readonly IReadOnlyDictionary<string, string> RoleNames = new Dictionary<string, string>
    {
        ["administrador"] = "administrador",
        ["cobrador"] = "cobrador",
        ["habitante"] = "habitante",
        ["superadministrador"] = "superadministrador",
    };

    private static readonly IReadOnlyDictionary<string, string> EntityNames = new Dictionary<string, string>
    {
        ["usuarios"] = "un usuario",
        ["pagos"] = "un cobro",
        ["gastos"] = "un gasto",
        ["ingresos"] = "un ingreso extra",
        ["entregas"] = "una entrega de dinero",
        ["categorias_ingreso"] = "una categoría de ingresos",
        ["viviendas"] = "una vivienda",
        ["familias"] = "una familia",
        ["habitantes"] = "un habitante",
        ["cuotas"] = "una cuota",
        ["periodos"] = "la generación de cargos de un mes",
        ["cargos"] = "un cargo de cuota",
        ["asignaciones"] = "una asignación de vivienda",
    };

    /// <param name="nameOf">Busca el nombre de una persona por su id (usuarios del equipo).</param>
    public static AuditDescription Describe(AuditEntry entry, Func<string?, string?>? nameOf = null)
    {
        var who = entry.UserName ?? "El sistema";
        var data = Parse(entry.DataJson);
        var target = Text(data, "name") ?? nameOf?.Invoke(entry.EntityId) ?? "un usuario";
        var notes = new List<string>();
        var changes = new List<AuditChange>();

        switch (entry.Action)
        {
            case "auth.login":
                return new($"{who} entró al sistema.", AuditKind.Access, changes, notes);

            case "auth.logout":
                return new($"{who} salió del sistema.", AuditKind.Access, changes, notes);

            case "auth.failed":
                if (Number(data, "attempt") is { } attempt)
                {
                    notes.Add($"Fue el intento {attempt} de 5. Al quinto, la cuenta se bloquea 15 minutos.");
                }
                return new($"Alguien intentó entrar a la cuenta de {who} con una contraseña equivocada.", AuditKind.Warning, changes, notes);

            case "auth.locked":
                if (Date(data, "until") is { } until)
                {
                    notes.Add($"Podrá volver a intentarlo a partir de las {until.ToLocalTime():HH:mm}.");
                }
                return new($"La cuenta de {who} se bloqueó 15 minutos por demasiados intentos fallidos.", AuditKind.Warning, changes, notes);

            case "auth.rejected_inactive":
                return new($"{who} intentó entrar, pero su cuenta está desactivada.", AuditKind.Warning, changes, notes);

            case "user.created":
                var role = Role(Text(data, "role"));
                if (Text(data, "email") is { } email)
                {
                    notes.Add($"Entrará con el correo {email}.");
                }
                return new($"{who} registró a {target}" + (role is null ? "." : $" como {role}."), AuditKind.Created, changes, notes);

            case "user.updated":
                var raw = data is { } d && d.TryGetProperty("changes", out var c) ? c : data;
                changes.AddRange(Changes(raw));
                return new($"{who} cambió los datos de {target}.", AuditKind.Changed, changes, notes);

            case "user.activated":
                notes.Add("Ya puede volver a entrar al sistema.");
                return new($"{who} volvió a activar la cuenta de {target}.", AuditKind.Created, changes, notes);

            case "user.deactivated":
                notes.Add("Ya no puede entrar al sistema. Su historial se conserva.");
                return new($"{who} desactivó la cuenta de {target}.", AuditKind.Disabled, changes, notes);

            case "device.registered":
                if (Text(data, "receipt_prefix") is { } prefix)
                {
                    notes.Add($"Sus recibos llevarán la clave {prefix} al inicio del folio.");
                }
                var device = Text(data, "name");
                return new(device is null ? $"{who} registró este equipo." : $"{who} registró el equipo «{device}».", AuditKind.Created, changes, notes);

            case "community.created":
                var admin = Text(data, "admin_name") ?? Text(data, "admin_email");
                if (admin is not null)
                {
                    notes.Add($"Su primer administrador es {admin}.");
                }
                return new($"Se registró la comunidad «{Text(data, "name") ?? "nueva"}».", AuditKind.Created, changes, notes);

            case "community.admin_changed":
                notes.Add("Lo hizo el superadministrador con su PIN de seguridad.");
                return new($"{who} cambió el administrador de la comunidad: ahora es {Text(data, "admin_name") ?? "otra persona"}.", AuditKind.Changed, changes, notes);

            case "community.deactivated":
                notes.Add("Mientras siga así, nadie de la comunidad entra ni sincroniza. No se borró nada.");
                return new($"{who} desactivó la comunidad.", AuditKind.Disabled, changes, notes);

            case "community.activated":
                return new($"{who} volvió a activar la comunidad.", AuditKind.Created, changes, notes);

            case "autorizacion.created":
                if (Text(data, "motivo") is { } paraQue)
                {
                    notes.Add($"Para: {paraQue}.");
                }
                return new($"{who} generó un código para que {Text(data, "cobrador") ?? "un cobrador"} registre una salida de hasta {MoneyOf(data, "max_amount_cents")}.", AuditKind.Created, changes, notes);

            case "autorizacion.used":
                return new($"{who} usó el código de {Text(data, "autorizado_por") ?? "el administrador"} en el gasto «{Text(data, "concepto") ?? ""}» de {MoneyOf(data, "amount_cents")}.", AuditKind.Changed, changes, notes);

            case "movement.voided":
                if (Text(data, "reason") is { } reason)
                {
                    notes.Add($"Motivo: «{reason}».");
                }
                notes.Add("El movimiento no se borró: queda guardado como anulado.");
                return new($"{who} anuló {Thing(entry.Entity, "un movimiento")}.", AuditKind.Voided, changes, notes);

            case "sync.accepted":
                return new($"Se guardó en el servidor {Thing(entry.Entity, "un cambio")} hecho en un equipo.", AuditKind.Sent, changes, notes);

            case "sync.rejected":
                if (Text(data, "message") is { } why)
                {
                    notes.Add($"Motivo: {why}");
                }
                return new($"El servidor no aceptó {Thing(entry.Entity, "un cambio")} hecho en un equipo.", AuditKind.Warning, changes, notes);

            case "cuota.created":
                if (Text(data, "note") is { } note)
                {
                    notes.Add($"Nota: «{note}».");
                }
                notes.Add("Los cargos ya generados no cambian; la cuota nueva aplica a los meses que se generen después.");
                return new($"{who} registró la cuota de {MoneyOf(data, "amount_cents")} al mes a partir de {MonthOf(Text(data, "valid_from"))}.", AuditKind.Created, changes, notes);

            case "cuota.updated":
                changes.AddRange(Changes(data is { } cd && cd.TryGetProperty("changes", out var cc) ? cc : data));
                return new($"{who} corrigió la cuota que aplica desde {MonthOf(Text(data, "valid_from"))}.", AuditKind.Changed, changes, notes);

            case "pago.created":
                if (data is { ValueKind: JsonValueKind.Object } pd && pd.TryGetProperty("conceptos", out var conceptos) && conceptos.ValueKind == JsonValueKind.Array)
                {
                    notes.Add("Pagó: " + string.Join(", ", conceptos.EnumerateArray().Select(c => c.GetString())) + ".");
                }
                return new($"{who} cobró {MoneyOf(data, "total_cents")} a la familia {Text(data, "familia") ?? ""} con el folio {Text(data, "folio") ?? ""}.", AuditKind.Created, changes, notes);

            case "multa.created":
                if (Text(data, "description") is { } motivo)
                {
                    notes.Add($"Motivo: «{motivo}».");
                }
                if (Text(data, "month") is { } mes)
                {
                    notes.Add($"Se cobra con el mes de {mes}.");
                }
                return new($"{who} asignó una multa de {MoneyOf(data, "amount_cents")} a la familia {Text(data, "familia") ?? ""}.".Replace(" .", "."), AuditKind.Warning, changes, notes);

            case "categoria_ingreso.created":
                return new($"{who} creó la categoría de ingresos «{Text(data, "name") ?? ""}».", AuditKind.Created, changes, notes);

            case "categoria_ingreso.updated":
                changes.AddRange(Changes(data is { } ud && ud.TryGetProperty("changes", out var uc) ? uc : data));
                return new($"{who} modificó la categoría de ingresos «{Text(data, "name") ?? ""}».", AuditKind.Changed, changes, notes);

            case "ingreso.created":
                if (Text(data, "received_on") is { } fecha)
                {
                    notes.Add($"Recibido el {fecha}.");
                }
                return new($"{who} registró un ingreso de {MoneyOf(data, "amount_cents")} en {Text(data, "categoria") ?? "una categoría"}.", AuditKind.Created, changes, notes);

            case "gasto.created":
                if (Text(data, "spent_on") is { } dia)
                {
                    notes.Add($"Fecha del gasto: {dia}.");
                }
                if (Text(data, "autorizado_por") is { } autorizo)
                {
                    notes.Add($"Pasó el tope de salidas; lo autorizó {autorizo} con un código.");
                }
                return new($"{who} registró un gasto de {MoneyOf(data, "amount_cents")} por «{Text(data, "concepto") ?? ""}», del fondo {Text(data, "fondo") ?? ""}.", AuditKind.Created, changes, notes);

            case "gasto.comprobante":
                return new($"{who} adjuntó el comprobante del gasto «{Text(data, "concepto") ?? ""}».", AuditKind.Changed, changes, notes);

            case "entrega.created":
                if (Number(data, "recibos") is { } recibos)
                {
                    notes.Add($"{recibos} recibo(s) por {MoneyOf(data, "expected_cents")}.");
                }
                if (Number(data, "received_cents") is { } recibido && Number(data, "expected_cents") is { } esperado && recibido != esperado)
                {
                    notes.Add($"{(recibido < esperado ? "Faltaron" : "Sobraron")} {Padron.PadronDirectory.Money(Math.Abs(recibido - esperado))}.");
                }
                if (Text(data, "note") is { } nota)
                {
                    notes.Add($"Nota: «{nota}».");
                }
                return new($"{who} recibió {MoneyOf(data, "received_cents")} de {Text(data, "cobrador") ?? "un cobrador"}.",
                    Number(data, "received_cents") == Number(data, "expected_cents") ? AuditKind.Created : AuditKind.Warning, changes, notes);

            case "asignacion.created":
                if (Text(data, "previous_cobrador") is { } previous)
                {
                    notes.Add($"Antes la cobraba {previous}.");
                }
                return new($"{who} asignó {Text(data, "address") ?? "una vivienda"} a {Text(data, "cobrador") ?? "un cobrador"}.", AuditKind.Created, changes, notes);

            case "asignacion.ended":
                notes.Add("La asignación terminó; su historial se conserva.");
                return new($"{who} quitó {Text(data, "address") ?? "una vivienda"} a {Text(data, "cobrador") ?? "un cobrador"}.", AuditKind.Disabled, changes, notes);

            case "periodo.generated":
                if (Number(data, "familias") is { } count)
                {
                    notes.Add($"{count} familia(s) con un cargo de {MoneyOf(data, "amount_cents")} cada una.");
                }
                return new($"{who} generó los cargos de {Text(data, "month") ?? "un mes"} por {MoneyOf(data, "total_cents")}.", AuditKind.Created, changes, notes);

            default:
                if (DescribePadron(entry, who, data, changes, notes) is { } padron)
                {
                    return padron;
                }
                return new($"{who}: {entry.Label}.", AuditKind.Changed, changes, notes);
        }
    }

    /// <summary>Padrón (M4): viviendas, familias y habitantes.</summary>
    private static AuditDescription? DescribePadron(AuditEntry entry, string who, JsonElement? data, List<AuditChange> changes, List<string> notes)
    {
        var parts = entry.Action.Split('.');
        if (parts.Length != 2 || parts[0] is not ("vivienda" or "familia" or "habitante"))
        {
            return null;
        }

        var (kind, verb) = (parts[0], parts[1]);
        var subject = kind switch
        {
            "vivienda" => $"la vivienda {Text(data, "address") ?? ""}".TrimEnd(),
            "familia" => $"la familia {Text(data, "name") ?? ""}".TrimEnd(),
            _ => Text(data, "name") ?? "un habitante",
        };

        // "dio de baja la vivienda…", pero "dio de baja a la familia…" y "a José…".
        var target = kind == "vivienda" ? subject : $"a {subject}";

        switch (verb)
        {
            case "created":
                var sentence = kind switch
                {
                    "familia" when Text(data, "address") is { } address => $"{who} registró a {subject} en {address}.",
                    "habitante" when Text(data, "familia") is { } familia => $"{who} registró a {subject} en la familia {familia}.",
                    "habitante" => $"{who} registró a {subject}.",
                    _ => $"{who} registró {subject}.",
                };
                return new(sentence, AuditKind.Created, changes, notes);

            case "updated":
                var raw = data is { } d && d.TryGetProperty("changes", out var c) ? c : data;
                changes.AddRange(Changes(raw));
                return new($"{who} cambió los datos de {subject}.", AuditKind.Changed, changes, notes);

            case "deactivated":
                var reason = Text(data, "reason");
                if (reason == "Baja de la vivienda")
                {
                    notes.Add("Se dio de baja junto con su vivienda.");
                }
                else if (reason == "Baja de la familia")
                {
                    notes.Add("Se dio de baja junto con su familia.");
                }
                else if (reason is not null)
                {
                    notes.Add($"Motivo: «{reason}».");
                }
                if (Number(data, "debt_cents") is { } debt and > 0)
                {
                    notes.Add($"Tenía un adeudo de {Padron.PadronDirectory.Money(debt)}; el adeudo se conserva.");
                }
                notes.Add("No se borró: sus datos y su historial se conservan.");
                return new($"{who} dio de baja {target}.", AuditKind.Disabled, changes, notes);

            case "activated":
                return new($"{who} volvió a dar de alta {target}.", AuditKind.Created, changes, notes);

            // PIN de la familia (el número nunca se guarda en la bitácora).
            case "pin_issued" when kind == "familia":
                return new($"{who} envió el PIN a {subject}{EmailSuffix(data)}.", AuditKind.Sent, changes, notes);

            case "pin_resent" when kind == "familia":
                notes.Add("El PIN anterior ya no sirve.");
                return new($"{who} envió un PIN nuevo a {subject}{EmailSuffix(data)}.", AuditKind.Sent, changes, notes);

            default:
                return null;
        }
    }

    private static string EmailSuffix(JsonElement? data) => Text(data, "email") is { } email ? $" ({email})" : "";

    private static IEnumerable<AuditChange> Changes(JsonElement? raw)
    {
        if (raw is not { ValueKind: JsonValueKind.Object } obj)
        {
            yield break;
        }

        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Name == "password_changed" || prop.Name == "password")
            {
                yield return new AuditChange("Contraseña", "—", "Se cambió");
                continue;
            }
            if (prop.Value.ValueKind != JsonValueKind.Object || !FieldNames.TryGetValue(prop.Name, out var field))
            {
                continue;
            }

            var before = Value(prop.Name, prop.Value, "from");
            var after = Value(prop.Name, prop.Value, "to");
            yield return new AuditChange(field, before, after);
        }
    }

    private static string MoneyOf(JsonElement? data, string property)
        => Number(data, property) is { } cents ? Padron.PadronDirectory.Money(cents) : "$0.00";

    /// <summary>"2026-11" o "2026-11-01" → "noviembre 2026".</summary>
    private static string MonthOf(string? date)
        => date is { Length: >= 7 } ? Cuotas.Months.Label(int.Parse(date[..4], CultureInfo.InvariantCulture), int.Parse(date[5..7], CultureInfo.InvariantCulture)) : "un mes";

    private static string Value(string field, JsonElement change, string side)
    {
        if (field == "amount_cents" && change.TryGetProperty(side, out var number) && number.ValueKind == JsonValueKind.Number)
        {
            return Padron.PadronDirectory.Money(number.GetInt64());
        }
        if (change.TryGetProperty(side, out var flag) && flag.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return flag.GetBoolean() ? "Sí" : "No";
        }
        var text = change.TryGetProperty(side, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (field == "valid_from" && text is { Length: >= 7 })
        {
            return MonthOf(text);
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            return "(vacío)";
        }

        return field switch
        {
            "role" => Capitalize(Role(text) ?? text),
            "phone" when text.Length == 10 => $"{text[..3]} {text[3..6]} {text[6..]}",
            _ => text,
        };
    }

    private static string Thing(string? entity, string fallback)
        => entity is not null && EntityNames.TryGetValue(entity, out var name) ? name : fallback;

    private static string? Role(string? role) => role is not null && RoleNames.TryGetValue(role, out var name) ? name : role;

    private static JsonElement? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(json).RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement? data, string property)
        => data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static long? Number(JsonElement? data, string property)
        => data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetInt64()
            : null;

    private static DateTimeOffset? Date(JsonElement? data, string property)
        => DateTimeOffset.TryParse(Text(data, property), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
