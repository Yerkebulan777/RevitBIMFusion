using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Xml;
using FamilyAutoValidator.Core;
using FamilyAutoValidator.Web;

namespace FamilyAutoValidator.Ui;

internal sealed partial class ValidationSettingsWindow : Window
{
    public ValidationSettingsWindow(IReadOnlyList<int>? availablePackageNumbers = null)
    {
        InitializeComponent();
        FamilyValidationSettings settings = FamilyValidationSettings.Load();
        _ = CredentialStore.TryGet(out string login, out _);
        Login.Text = login.Length > 0 ? login : settings.Login;
        PackageNumber.Text = settings.PackageNumber?.ToString() ?? string.Empty;
        if (availablePackageNumbers is not null)
        {
            PackageNumber.ItemsSource = availablePackageNumbers;
            PackageNumber.Text = string.Empty;
            ShowStatus($"Сохранённый ПЧ {settings.PackageNumber} недоступен. Выберите ПЧ из списка.", Brushes.Firebrick);
        }
    }

    private async void Check(object sender, RoutedEventArgs args)
    {
        string login = Login.Text;
        string password = Password.Password;
        if (password.Length == 0 && !TryGetSavedPassword(login, out password))
        {
            ShowStatus("Введите пароль для входа.", Brushes.Firebrick);
            return;
        }

        if (await LoadPackageNumbersAsync(login, password) is { } packages)
        {
            ShowStatus($"Вход выполнен. Доступно ПЧ: {packages.Count}.", Brushes.SeaGreen);
        }
    }

    private async void Submit(object sender, RoutedEventArgs args)
    {
        if (!int.TryParse(PackageNumber.Text, out int packageNumber))
        {
            ShowStatus("Укажите ПЧ числом.", Brushes.Firebrick);
            return;
        }

        string login = Login.Text;
        if (string.IsNullOrWhiteSpace(login))
        {
            ShowStatus("Введите логин для входа.", Brushes.Firebrick);
            return;
        }

        string enteredPassword = Password.Password;
        string password = enteredPassword;
        if (password.Length == 0 && !TryGetSavedPassword(login, out password))
        {
            ShowStatus("Введите пароль для входа.", Brushes.Firebrick);
            return;
        }

        if (await LoadPackageNumbersAsync(login, password) is not { } packages)
        {
            return;
        }

        if (!packages.Contains(packageNumber))
        {
            ShowStatus($"ПЧ {packageNumber} нет в списке доступных.", Brushes.Firebrick);
            return;
        }

        if (enteredPassword.Length > 0)
        {
            try
            {
                CredentialStore.Save(login, password);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or XmlException or ArgumentException)
            {
                ShowStatus($"Не удалось сохранить учётные данные: {CredentialStore.FilePath}", Brushes.Firebrick);
                return;
            }
        }

        var settings = new FamilyValidationSettings { PackageNumber = packageNumber };
        if (!settings.TrySave())
        {
            ShowStatus($"Не удалось записать файл настроек: {FamilyValidationSettings.FilePath}", Brushes.Firebrick);
            return;
        }

        DialogResult = true;
    }

    private async Task<List<int>?> LoadPackageNumbersAsync(string login, string password)
    {
        try
        {
            List<int> packages = await Task.Run(() =>
            {
                var tokens = new FmTokenState();
                FmAuthClient.Login(login, password, tokens);
                return FmApiClient.GetPackageNumbers(tokens);
            });
            if (!IsVisible)
            {
                return null;
            }
            PackageNumber.ItemsSource = packages;
            return packages;
        }
        catch (Exception ex) when (ex is FamilyValidationException or System.Net.Http.HttpRequestException or OperationCanceledException)
        {
            ShowStatus(ex.Message, Brushes.Firebrick);
            return null;
        }
    }

    private static bool TryGetSavedPassword(string login, out string password)
    {
        return CredentialStore.TryGet(out string storedLogin, out password) && storedLogin == login;
    }

    private void ShowStatus(string message, Brush color)
    {
        Status.Text = message;
        Status.Foreground = color;
    }
}
