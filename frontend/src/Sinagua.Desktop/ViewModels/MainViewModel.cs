using CommunityToolkit.Mvvm.ComponentModel;

namespace Sinagua.Desktop.ViewModels;

/// <summary>Raíz de la ventana: muestra el login y, al entrar, el menú de módulos.</summary>
public partial class MainViewModel : ViewModelBase
{
    private readonly ConnectionStatusViewModel _connection;

    [ObservableProperty]
    private ViewModelBase _currentPage;

    public MainViewModel(ConnectionStatusViewModel connection)
    {
        _connection = connection;
        _currentPage = new LoginViewModel(OnLoggedIn);
    }

    private void OnLoggedIn(string userName) => CurrentPage = new ShellViewModel(userName, _connection);
}
