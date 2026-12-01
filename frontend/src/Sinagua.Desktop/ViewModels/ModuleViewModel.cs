using System.Collections.Generic;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Sinagua.Desktop.ViewModels;

/// <summary>Entrada del menú. Los módulos que aún no existen muestran su descripción.</summary>
public partial class ModuleViewModel(string title, string milestone, string description, string icon, params string[] panels) : ViewModelBase
{
    /// <summary>Si sale en el menú lateral (Alertas se abre con la campanita de arriba).</summary>
    public bool InMenu { get; init; } = true;

    /// <summary>Bloqueado por la guía de primera vez hasta que se diga cómo se cobra.</summary>
    [ObservableProperty]
    private bool _isLocked;

    public const string UsersKey = "Usuarios y permisos";

    public const string CommunitiesKey = "Comunidades";
    public const string SuperAdminsKey = "Superadministradores";
    public const string SuperBitacoraKey = "Bitácora general";

    public const string AuditKey = "Bitácora";

    public const string PadronKey = "Registro";

    public const string CuotasKey = "Cuotas y paquetes";

    public const string HomeKey = "Inicio";

    /// <summary>Entradas (ingresos extras) y salidas (gastos) en una sola pantalla.</summary>
    public const string DineroKey = "Dinero";

    public const string EntregasKey = "Entregas y cortes";

    public const string AlertasKey = "Alertas";

    public const string ReportesKey = "Reportes";

    public const string CobranzaKey = "Cobranza";

    /// <summary>Códigos para gastos del cobrador que pasan el tope (Fase 3).</summary>
    public const string AutorizacionesKey = "Autorizaciones";

    /// <summary>Cómo aparece la comunidad en la página web pública.</summary>
    public const string PaginaWebKey = "Página web";

    /// <summary>Datos de la cuenta y su foto (se abre desde el nombre, abajo del menú).</summary>
    public const string PerfilKey = "Mi perfil";

    /// <summary>Clave del módulo (no cambia).</summary>
    public string Title { get; } = title;

    /// <summary>Nombre que se ve en el menú y arriba de la pantalla; si no se da, es la clave.</summary>
    public string Label { get; init; } = title;

    public string Milestone { get; } = milestone;

    public string Description { get; } = description;

    public string MilestoneLabel => $"Llega en {Milestone}";

    public Geometry Icon { get; } = StreamGeometry.Parse(icon);

    /// <summary>Paneles (roles) que ven este módulo.</summary>
    public IReadOnlyCollection<string> Panels { get; } = panels;
}

/// <summary>Trazos de los íconos del menú (24x24).</summary>
public static class ModuleIcons
{
    public const string House = "M12,3L2,12H5V20H10V14H14V20H19V12H22L12,3Z";
    public const string Home = "M10,20V14H14V20H19V12H22L12,3L2,12H5V20H10Z";
    public const string People = "M16,13C15.7,13 15.4,13 15,13.1C16.2,13.9 17,15 17,16.5V19H23V16.5C23,14.2 18.3,13 16,13M8,13C5.7,13 1,14.2 1,16.5V19H15V16.5C15,14.2 10.3,13 8,13M8,11A3,3 0 0,0 11,8A3,3 0 0,0 8,5A3,3 0 0,0 5,8A3,3 0 0,0 8,11M16,11A3,3 0 0,0 19,8A3,3 0 0,0 16,5A3,3 0 0,0 13,8A3,3 0 0,0 16,11Z";
    public const string Calendar = "M7,2H9V4H15V2H17V4H19A2,2 0 0,1 21,6V20A2,2 0 0,1 19,22H5A2,2 0 0,1 3,20V6A2,2 0 0,1 5,4H7V2M5,9V20H19V9H5M7,11H12V16H7V11Z";
    public const string Walk = "M12,2A2,2 0 0,1 14,4A2,2 0 0,1 12,6A2,2 0 0,1 10,4A2,2 0 0,1 12,2M10.5,7H13.5L17,11L15.6,12.4L14,10.8V15L16,22H14L12.5,17L11,22H9L11,15V10.8L9.4,12.4L8,11L10.5,7Z";
    public const string Cash = "M2,6H22V18H2V6M4,8V16H20V8H4M12,9A3,3 0 0,1 15,12A3,3 0 0,1 12,15A3,3 0 0,1 9,12A3,3 0 0,1 12,9M5,9H7V11H5V9M17,13H19V15H17V13Z";
    public const string Drop = "M12,2.5C12,2.5 5,10.2 5,14.8A7,7 0 0,0 19,14.8C19,10.2 12,2.5 12,2.5Z";
    public const string Receipt = "M5,2H19V22L17,20.5L15,22L13,20.5L11,22L9,20.5L7,22L5,20.5V2M8,7V9H16V7H8M8,11V13H16V11H8M8,15V17H13V15H8Z";
    public const string Swap = "M7,10L3,14L7,18V15H14V13H7V10M17,6V9H10V11H17V14L21,10L17,6Z";
    public const string Bell = "M21,19V20H3V19L5,17V11C5,7.9 7,5.2 10,4.3V4A2,2 0 0,1 12,2A2,2 0 0,1 14,4V4.3C17,5.2 19,7.9 19,11V17L21,19M14,21A2,2 0 0,1 12,23A2,2 0 0,1 10,21H14Z";
    public const string Chart = "M3,3H5V19H21V21H3V3M7,13H10V17H7V13M12,9H15V17H12V9M17,5H20V17H17V5Z";
    public const string History = "M13,3A9,9 0 0,0 4,12H1L5,16L9,12H6A7,7 0 0,1 13,5A7,7 0 0,1 20,12A7,7 0 0,1 13,19C11.1,19 9.3,18.2 8.1,16.9L6.6,18.3C8.3,20 10.5,21 13,21A9,9 0 0,0 22,12A9,9 0 0,0 13,3M12,8V13L16.3,15.5L17,14.3L13.5,12.2V8H12Z";
    public const string Shield = "M12,1L3,5V11C3,16.5 6.8,21.7 12,23C17.2,21.7 21,16.5 21,11V5L12,1M12,11.9H19C18.5,16 15.7,19.7 12,20.9V12H5V6.3L12,3.2V11.9Z";
    public const string Key = "M7,14A2,2 0 0,1 5,12A2,2 0 0,1 7,10A2,2 0 0,1 9,12A2,2 0 0,1 7,14M12.6,10C11.8,7.7 9.6,6 7,6A6,6 0 0,0 1,12A6,6 0 0,0 7,18C9.6,18 11.8,16.3 12.6,14H16V18H20V14H23V10H12.6Z";
    public const string Globe = "M12,2A10,10 0 1,0 22,12A10,10 0 0,0 12,2M18.9,8H16A15.6,15.6 0 0,0 14.6,4.4A8,8 0 0,1 18.9,8M12,4C12.8,5.2 13.5,6.5 13.9,8H10.1C10.5,6.5 11.2,5.2 12,4M4.3,14A8.2,8.2 0 0,1 4,12C4,11.3 4.1,10.6 4.3,10H7.6C7.5,10.7 7.5,11.3 7.5,12C7.5,12.7 7.5,13.3 7.6,14H4.3M5.1,16H8A15.6,15.6 0 0,0 9.4,19.6A8,8 0 0,1 5.1,16M8,8H5.1A8,8 0 0,1 9.4,4.4A15.6,15.6 0 0,0 8,8M12,20C11.2,18.8 10.5,17.5 10.1,16H13.9C13.5,17.5 12.8,18.8 12,20M14.3,14H9.7C9.6,13.3 9.5,12.7 9.5,12C9.5,11.3 9.6,10.7 9.7,10H14.3C14.4,10.7 14.5,11.3 14.5,12C14.5,12.7 14.4,13.3 14.3,14M14.6,19.6C15.2,18.5 15.7,17.3 16,16H18.9A8,8 0 0,1 14.6,19.6M16.4,14C16.5,13.3 16.5,12.7 16.5,12C16.5,11.3 16.5,10.7 16.4,10H19.7C19.9,10.6 20,11.3 20,12C20,12.7 19.9,13.4 19.7,14H16.4Z";
    public const string Building = "M12,3L2,8V10H22V8L12,3M4,12V18H7V12H4M10.5,12V18H13.5V12H10.5M17,12V18H20V12H17M2,20V22H22V20H2Z";
}
