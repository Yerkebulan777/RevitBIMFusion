using AIFramework.Models;
using AIManager.Services;
using AIManager.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;

namespace AIManager.ViewModels
{
    public partial class ModelManagementViewModel : ObservableObject
    {
        private readonly AIModelRepository _modelRepository;

        [ObservableProperty]
        private ObservableCollection<AIModel> _models;

        [ObservableProperty]
        private AIModel? _selectedModel;

        public ModelManagementViewModel()
        {
            _modelRepository = AIModelRepository.Instance;
            _models = _modelRepository.Models;
        }

        [RelayCommand]
        private void AddModel()
        {
            AddModelDialog dialog = new();
            if (dialog.ShowDialog() == true)
            {
                // Model is added through the dialog's ViewModel
                // Refresh is automatic via ObservableCollection
            }
        }

        [RelayCommand(CanExecute = nameof(CanModifyModel))]
        private void DeleteModel()
        {
            if (SelectedModel == null)
            {
                return;
            }

            _modelRepository.DeleteModel(SelectedModel.Id);
        }

        [RelayCommand(CanExecute = nameof(CanConfigureApiKey))]
        private void ConfigureApiKey()
        {
            if (SelectedModel == null || SelectedModel.Type != ModelType.Cloud)
            {
                return;
            }

            ApiKeyDialog dialog = new(SelectedModel);
            _ = dialog.ShowDialog();
        }

        public event EventHandler? RequestClose;

        [RelayCommand]
        private void SaveChanges()
        {
            _modelRepository.SaveModels();
            RequestClose?.Invoke(this, EventArgs.Empty);
        }

        private bool CanModifyModel()
        {
            return SelectedModel != null;
        }

        private bool CanConfigureApiKey()
        {
            return SelectedModel != null && SelectedModel.Type == ModelType.Cloud;
        }

        partial void OnSelectedModelChanged(AIModel? value)
        {
            DeleteModelCommand.NotifyCanExecuteChanged();
            ConfigureApiKeyCommand.NotifyCanExecuteChanged();
        }
    }
}
