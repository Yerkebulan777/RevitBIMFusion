using AIManager.Models;
using AIManager.Security;
using CommonUtils.FileSystem;
using Newtonsoft.Json;
using System.Collections.ObjectModel;
using System.IO;

namespace AIManager.Services
{
    /// <summary>
    /// Repository for managing AI model configurations and persistence.
    /// </summary>
    public class ModelRepository
    {
        private static readonly Lazy<ModelRepository> _instance = new(() => new ModelRepository());
        public static ModelRepository Instance => _instance.Value;

        private readonly string _modelsFilePath;
        private readonly string _modelsBackupFilePath;
        private readonly SecureStorage _secureStorage;

        public ObservableCollection<AIModel> Models { get; private set; } = [];

        private ModelRepository()
        {
            _secureStorage = new SecureStorage();

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string directoryPath = Path.Combine(appData, "AIManager");

            PathHelper.EnsureDirectory(directoryPath);

            _modelsFilePath = Path.Combine(directoryPath, "models.json");
            _modelsBackupFilePath = Path.Combine(directoryPath, "models.json.bak");

            LoadModels();
        }

        public void LoadModels()
        {
            if (!File.Exists(_modelsFilePath) && File.Exists(_modelsBackupFilePath))
            {
                File.Copy(_modelsBackupFilePath, _modelsFilePath);
            }

            try
            {
                if (File.Exists(_modelsFilePath))
                {
                    string json = File.ReadAllText(_modelsFilePath);
                    List<AIModel> loadedModels = JsonConvert.DeserializeObject<List<AIModel>>(json) ?? [];
                    Models = new ObservableCollection<AIModel>(loadedModels);
                }
                else
                {
                    Models = new ObservableCollection<AIModel>(CreateDefaultModels());
                    SaveModels();
                }
            }
            catch
            {
                Models = new ObservableCollection<AIModel>(CreateDefaultModels());
            }
        }

        public void SaveModels()
        {
            try
            {
                if (File.Exists(_modelsFilePath))
                {
                    File.Copy(_modelsFilePath, _modelsBackupFilePath, true);
                }

                string json = JsonConvert.SerializeObject(Models, Formatting.Indented);
                File.WriteAllText(_modelsFilePath, json);
            }
            catch { }
        }

        public string? GetDecryptedApiKey(AIModel model)
        {
            return model.Type == ModelType.Cloud && !string.IsNullOrEmpty(model.EncryptedApiKey)
                ? _secureStorage.DecryptValue(model.EncryptedApiKey)
                : null;
        }

        public void SetEncryptedApiKey(AIModel model, string plainTextApiKey)
        {
            if (model.Type == ModelType.Cloud && !string.IsNullOrEmpty(plainTextApiKey))
            {
                model.EncryptedApiKey = _secureStorage.EncryptValue(plainTextApiKey);
            }
        }

        public void AddOrUpdateModel(AIModel model)
        {
            AIModel? existing = Models.FirstOrDefault(m => m.Id == model.Id);
            if (existing != null)
            {
                Models[Models.IndexOf(existing)] = model;
            }
            else
            {
                Models.Add(model);
            }

            SaveModels();
        }

        public void DeleteModel(Guid modelId)
        {
            AIModel? model = Models.FirstOrDefault(m => m.Id == modelId);
            if (model != null && Models.Remove(model))
            {
                SaveModels();
            }
        }

        private List<AIModel> CreateDefaultModels()
        {
            List<AIModel> models = [];

            string? openaiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
            string? anthropicKey = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");

            AIModel gpt4o = new() { Name = "GPT-4o", ModelIdentifier = "gpt-4o", Provider = ModelProvider.OpenAI, IsEnabled = !string.IsNullOrEmpty(openaiKey) };
            if (openaiKey != null)
            {
                SetApiKeyIfValid(gpt4o, openaiKey);
            }

            models.Add(gpt4o);

            AIModel gpt4oMini = new() { Name = "GPT-4o Mini", ModelIdentifier = "gpt-4o-mini", Provider = ModelProvider.OpenAI, IsEnabled = !string.IsNullOrEmpty(openaiKey) };
            if (openaiKey != null)
            {
                SetApiKeyIfValid(gpt4oMini, openaiKey);
            }

            models.Add(gpt4oMini);

            AIModel claude = new() 
            {
                Name = "Claude 3.5 Sonnet",
                Provider = ModelProvider.Claude,
                ModelIdentifier = "claude-3-5-sonnet-20241022",
                IsEnabled = !string.IsNullOrEmpty(anthropicKey) 
            };

            if (anthropicKey != null)
            {
                SetApiKeyIfValid(claude, anthropicKey);
            }

            models.Add(claude);

            models.Add(new AIModel { Name = "Gemini Pro", ModelIdentifier = "gemini-pro", Provider = ModelProvider.Gemini, IsEnabled = false });
            models.Add(new AIModel { Name = "Qwen", ModelIdentifier = "qwen-max", Provider = ModelProvider.Qwen, IsEnabled = false });
            models.Add(new AIModel { Name = "DeepSeek", ModelIdentifier = "deepseek-chat", Provider = ModelProvider.DeepSeek, IsEnabled = false });
            models.Add(new AIModel { Name = "Local Model", Provider = ModelProvider.Local, ModelPath = "C:\\Path\\To\\Model.gguf", IsEnabled = false });

            return models;
        }

        private void SetApiKeyIfValid(AIModel model, string apiKey)
        {
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                SetEncryptedApiKey(model, apiKey);
            }
        }
    }
}
