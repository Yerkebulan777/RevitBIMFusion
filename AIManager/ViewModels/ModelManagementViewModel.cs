using AIManager.Models;
using AIManager.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;

namespace AIManager.ViewModels
{
    public partial class ModelManagementViewModel : ObservableObject
    {
        private readonly ModelRepository _modelRepository;
        private readonly IDialogService _dialogService;

        [ObservableProperty]
        private ObservableCollection<AIModel> _models;

        [ObservableProperty]
        private AIModel? _selectedModel;

        public ModelManagementViewModel(IDialogService dialogService)
        {
            _dialogService = dialogService;
            _modelRepository = ModelRepository.Instance;
            _models = _modelRepository.Models;
        }

        [RelayCommand]
        private void AddModel()
        {
            _dialogService.ShowAddModelDialog();
        }

        [RelayCommand(CanExecute = nameof(CanModifyModel))]
        private void DeleteModel()
        {
            if (SelectedModel != null)
            {
                _modelRepository.DeleteModel(SelectedModel.Id);
            }
        }

        [RelayCommand(CanExecute = nameof(CanConfigureApiKey))]
        private void ConfigureApiKey()
        {
            if (SelectedModel != null && SelectedModel.Type == ModelType.Cloud)
            {
                _dialogService.ShowApiKeyDialog(SelectedModel);
            }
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
