using System.Windows;
using System.Windows.Media;
using FamilyAutoValidator.Core;
using FamilyAutoValidator.Web;

namespace FamilyAutoValidator.Ui;

internal sealed partial class ValidationSettingsWindow : Window
{
    private List<int> _packageNumbers = [];

    public ValidationSettingsWindow()
    {
        InitializeComponent();
        FamilyValidationSettings settings = FamilyValidationSettings.Load();
        _ = CredentialStore.TryGet(out string login, out _);
        Login.Text = login.Length > 0 ? login : settings.Login;
        PackageNumber.Text = settings.PackageNumber?.ToString() ?? string.Empty;
    }

    private void Check(object sender, RoutedEventArgs args)
    {
        try
        {
            var tokens = new FmTokenState();
            FmAuthClient.Login(Login.Text, Password.Password, tokens);
            _packageNumbers = FmApiClient.GetPackageNumbers(tokens);
            PackageNumber.ItemsSource = _packageNumbers;
            ShowStatus($"Вход выполнен. Доступно ПЧ: {_packageNumbers.Count}.", Brushes.SeaGreen);
        }
        catch (Exception ex) when (ex is FamilyValidationException or System.Net.Http.HttpRequestException)
        {
            ShowStatus(ex.Message, Brushes.Firebrick);
        }
    }

    private void Submit(object sender, RoutedEventArgs args)
    {
        if (!int.TryParse(PackageNumber.Text, out int packageNumber))
        {
            ShowStatus("Укажите ПЧ числом.", Brushes.Firebrick);
            return;
        }

        if (_packageNumbers.Count > 0 && !_packageNumbers.Contains(packageNumber))
        {
            ShowStatus($"ПЧ {packageNumber} нет в списке доступных. Нажмите «Проверить вход».", Brushes.Firebrick);
            return;
        }

        if (Password.Password.Length == 0 && (!CredentialStore.TryGet(out string storedLogin, out _) || storedLogin != Login.Text))
        {
            ShowStatus("Введите пароль для входа.", Brushes.Firebrick);
            return;
        }

        if (Password.Password.Length > 0)
        {
            CredentialStore.Save(Login.Text, Password.Password);
        }

        var settings = new FamilyValidationSettings { Login = Login.Text, PackageNumber = packageNumber };
        if (!settings.TrySave())
        {
            ShowStatus($"Не удалось записать файл настроек: {FamilyValidationSettings.FilePath}", Brushes.Firebrick);
            return;
        }

        DialogResult = true;
    }

    private void ShowStatus(string message, Brush color)
    {
        Status.Text = message;
        Status.Foreground = color;
    }
}
