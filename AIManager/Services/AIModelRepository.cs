using AIFramework.Models;
using AIFramework.Security;
using CommonUtils.FileSystem;
using CommonUtils.Logger;
using Newtonsoft.Json;
using System.Collections.ObjectModel;
using System.IO;

namespace AIManager.Services
{
    /// <summary>
    /// Repository for managing AI model configurations and persistence.
    /// Renamed from ModelManager to avoid conflicts with AIAssistant.Models.ModelManager.
    /// </summary>
    public class AIModelRepository
    {
        private readonly IModuleLogger _logger;
        private readonly string _modelsFilePath;
        private readonly string _modelsBackupFilePath;
        private readonly SecureStorage _secureStorage;
        public static AIModelRepository Instance => LazyInstance.Value;
        public ObservableCollection<AIModel> Models { get; set; } = [];

        public static readonly Lazy<AIModelRepository> LazyInstance = new(() => new AIModelRepository());

        private AIModelRepository()
        {
            _secureStorage = new SecureStorage();
            _logger = ModuleLogger.Create<AIModelRepository>();

            string logDirectoryPath = Path.GetDirectoryName(_logger.LogFilePath)!;
            string directoryPath = Path.Combine(logDirectoryPath, "AIModelManager");

            PathHelper.EnsureDirectory(directoryPath);

            _modelsFilePath = Path.Combine(directoryPath, "models.json");
            _modelsBackupFilePath = Path.Combine(directoryPath, "models.json.bak");

            LoadModels();
        }

        public void LoadModels()
        {
            if (!File.Exists(_modelsFilePath) && File.Exists(_modelsBackupFilePath))
            {
                _logger.Warning("Main models file not found, restoring from backup.");
                File.Copy(_modelsBackupFilePath, _modelsFilePath);
            }

            try
            {
                if (File.Exists(_modelsFilePath))
                {
                    string json = File.ReadAllText(_modelsFilePath);
                    List<AIModel> loadedModels = JsonConvert.DeserializeObject<List<AIModel>>(json) ?? [];
                    Models = new ObservableCollection<AIModel>(loadedModels);
                    _logger.Information("Loaded {ModelsCount} models.", Models.Count);
                }
                else
                {
                    Models = new ObservableCollection<AIModel>(CreateDefaultModels());
                    SaveModels();
                    _logger.Information("Created and saved default model list.");
                }
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to load models. Creating default list.");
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
                _logger.Information("Models successfully saved.");
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to save models.");
            }
        }

        public string? GetDecryptedApiKey(AIModel model)
        {
            bool isValidCloudModel = model.Type == ModelType.Cloud && !string.IsNullOrEmpty(model.EncryptedApiKey);
            return isValidCloudModel ? _secureStorage.DecryptValue(model.EncryptedApiKey) : null;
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
            AIModel? existingModel = Models.FirstOrDefault(md => md.Id == model.Id);

            if (existingModel != null && Models.Contains(existingModel))
            {
                Models[Models.IndexOf(existingModel)] = model;
            }
            else
            {
                Models.Add(model);
            }

            SaveModels();
        }

        public void DeleteModel(Guid modelId)
        {
            AIModel? modelToRemove = Models.FirstOrDefault(md => md.Id == modelId);

            if (modelToRemove != null && Models.Remove(modelToRemove))
            {
                SaveModels();
            }
        }

        private List<AIModel> CreateDefaultModels()
        {
            List<AIModel> defaultModels = [];

            // Preset OpenAI models
            AIModel gpt4o = new()
            {
                Name = "GPT-4o",
                ModelIdentifier = "gpt-4o",
                Provider = ModelProvider.OpenAI,
                IsEnabled = true
            };
            SetEncryptedApiKey(gpt4o, Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? "");
            defaultModels.Add(gpt4o);

            AIModel gpt4oMini = new()
            {
                Name = "GPT-4o Mini",
                ModelIdentifier = "gpt-4o-mini",
                Provider = ModelProvider.OpenAI,
                IsEnabled = true
            };
            SetEncryptedApiKey(gpt4oMini, Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? "");
            defaultModels.Add(gpt4oMini);

            // Preset Claude models
            AIModel claude35Sonnet = new()
            {
                Name = "Claude 3.5 Sonnet",
                ModelIdentifier = "claude-3-5-sonnet-20241022",
                Provider = ModelProvider.Claude,
                IsEnabled = true
            };
            SetEncryptedApiKey(claude35Sonnet, Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY") ?? "");
            defaultModels.Add(claude35Sonnet);

            // Preset Gemini models
            AIModel geminiPro = new()
            {
                Name = "Gemini Pro",
                ModelIdentifier = "gemini-pro",
                Provider = ModelProvider.Gemini,
                IsEnabled = false
            };
            SetEncryptedApiKey(geminiPro, Environment.GetEnvironmentVariable("GEMINI_API_KEY") ?? "");
            defaultModels.Add(geminiPro);

            // Preset Qwen models
            AIModel qwen = new()
            {
                Name = "Qwen",
                ModelIdentifier = "qwen-max",
                Provider = ModelProvider.Qwen,
                IsEnabled = false
            };
            SetEncryptedApiKey(qwen, Environment.GetEnvironmentVariable("QWEN_API_KEY") ?? "");
            defaultModels.Add(qwen);

            // Preset DeepSeek models
            AIModel deepSeek = new()
            {
                Name = "DeepSeek",
                ModelIdentifier = "deepseek-chat",
                Provider = ModelProvider.DeepSeek,
                IsEnabled = false
            };
            SetEncryptedApiKey(deepSeek, Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY") ?? "");
            defaultModels.Add(deepSeek);

            // Local model placeholder
            AIModel localModel = new()
            {
                Name = "Local Model",
                Provider = ModelProvider.Local,
                ModelPath = "C:\\Path\\To\\Your\\Model.gguf",
                IsEnabled = false
            };
            defaultModels.Add(localModel);

            return defaultModels;
        }
    }
}
