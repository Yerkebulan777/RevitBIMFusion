using AIModelManager.Models;
using AIModelManager.Services;
using AIModelManager.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;

namespace AIModelManager.ViewModels
{
    public partial class ModelManagementViewModel : ObservableObject
    {
        private readonly ModelManager _modelManager;

        [ObservableProperty]
        private ObservableCollection<AIModel> _models;

        [ObservableProperty]
        private AIModel? _selectedModel;

        public ModelManagementViewModel()
        {
            _modelManager = ModelManager.Instance;
            _models = _modelManager.Models;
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

            _modelManager.DeleteModel(SelectedModel.Id);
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
            _modelManager.SaveModels();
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
