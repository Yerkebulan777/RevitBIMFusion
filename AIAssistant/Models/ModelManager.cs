using AIFramework.Models;
using AIFramework.Security;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using System.Collections.ObjectModel;
using System.IO;
using Newtonsoft.Json;

namespace AIAssistant.Models
{
    public class ModelManager
    {
        private readonly ILogger<ModelManager> _logger;
        private readonly string _modelsFilePath;
        private readonly string _modelsBackupFilePath;
        private readonly SecureStorage _secureStorage;
        public static ModelManager Instance => LazyInstance.Value;
        public ObservableCollection<AIModel> Models { get; set; } = [];

        public static readonly Lazy<ModelManager> LazyInstance = new(() => new ModelManager());

        private ModelManager()
        {
            _secureStorage = new SecureStorage();
            _logger = LoggerFactory.Create(b => b.AddDebug().SetMinimumLevel(LogLevel.Information)).CreateLogger<ModelManager>();

            string baseDirectoryPath = Path.GetDirectoryName(AppContext.BaseDirectory)!;
            string directoryPath = Path.Combine(baseDirectoryPath, "AIAssistant");

            PathHelper.EnsureDirectory(directoryPath);

            _modelsFilePath = Path.Combine(directoryPath, "models.json");
            _modelsBackupFilePath = Path.Combine(directoryPath, "models.json.bak");

            LoadModels();
        }

        public void LoadModels()
        {
            if (!File.Exists(_modelsFilePath) && File.Exists(_modelsBackupFilePath))
            {
                _logger.LogWarning("Основной файл моделей не найден, восстанавливаем резервную копию.");
                File.Copy(_modelsBackupFilePath, _modelsFilePath);
            }

            try
            {
                if (File.Exists(_modelsFilePath))
                {
                    string json = File.ReadAllText(_modelsFilePath);
                    List<AIModel> loadedModels = JsonConvert.DeserializeObject<List<AIModel>>(json) ?? [];
                    Models = new ObservableCollection<AIModel>(loadedModels);
                    _logger.LogInformation("Загружено {ModelsCount} моделей.", Models.Count);
                }
                else
                {
                    Models = new ObservableCollection<AIModel>(CreateDefaultModels());
                    SaveModels();
                    _logger.LogInformation("Создан и сохранён список моделей по умолчанию.");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Не удалось загрузить состояния моделей. Создаём список по умолчанию.");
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
                _logger.LogInformation("Состояние моделей сохранено.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Не удалось сохранить состояние моделей.");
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

        private void SetEncryptedApiKeyIfValid(AIModel model, string? plainTextApiKey)
        {
            if (!string.IsNullOrWhiteSpace(plainTextApiKey))
            {
                SetEncryptedApiKey(model, plainTextApiKey!);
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

            string? qwenApiKey = Environment.GetEnvironmentVariable("QWEN_API_KEY");
            string? openaiApiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
            string? geminiApiKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
            string? deepseekApiKey = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");

            // Преднастроенные модели OpenAI
            AIModel gpt4o = new()
            {
                Name = "GPT-4o",
                ModelIdentifier = "gpt-4o",
                Provider = ModelProvider.OpenAI,
                IsEnabled = !string.IsNullOrWhiteSpace(openaiApiKey)
            };
            SetEncryptedApiKeyIfValid(gpt4o, openaiApiKey);
            defaultModels.Add(gpt4o);

            AIModel gpt4oMini = new()
            {
                Name = "GPT-4o Mini",
                ModelIdentifier = "gpt-4o-mini",
                Provider = ModelProvider.OpenAI,
                IsEnabled = !string.IsNullOrWhiteSpace(openaiApiKey)
            };
            SetEncryptedApiKeyIfValid(gpt4oMini, openaiApiKey);
            defaultModels.Add(gpt4oMini);

            AIModel gpt4 = new()
            {
                Name = "GPT-4",
                ModelIdentifier = "gpt-4",
                Provider = ModelProvider.OpenAI,
                IsEnabled = !string.IsNullOrWhiteSpace(openaiApiKey)
            };
            SetEncryptedApiKeyIfValid(gpt4, openaiApiKey);
            defaultModels.Add(gpt4);

            AIModel gpt4Turbo = new()
            {
                Name = "GPT-4 Turbo",
                ModelIdentifier = "gpt-4-turbo-preview",
                Provider = ModelProvider.OpenAI,
                IsEnabled = !string.IsNullOrWhiteSpace(openaiApiKey)
            };
            SetEncryptedApiKeyIfValid(gpt4Turbo, openaiApiKey);
            defaultModels.Add(gpt4Turbo);

            AIModel gpt35Turbo = new()
            {
                Name = "GPT-3.5 Turbo",
                ModelIdentifier = "gpt-3.5-turbo",
                Provider = ModelProvider.OpenAI,
                IsEnabled = !string.IsNullOrWhiteSpace(openaiApiKey)
            };
            SetEncryptedApiKeyIfValid(gpt35Turbo, openaiApiKey);
            defaultModels.Add(gpt35Turbo);


            // Преднастроенные модели Gemini
            AIModel geminiPro = new()
            {
                Name = "Gemini Pro",
                ModelIdentifier = "gemini-pro",
                Provider = ModelProvider.Gemini,
                IsEnabled = !string.IsNullOrWhiteSpace(geminiApiKey)
            };
            SetEncryptedApiKeyIfValid(geminiPro, geminiApiKey);
            defaultModels.Add(geminiPro);

            // Преднастроенные модели Qwen
            AIModel qwen = new()
            {
                Name = "Qwen",
                ModelIdentifier = "qwen-max",
                Provider = ModelProvider.Qwen,
                IsEnabled = !string.IsNullOrWhiteSpace(qwenApiKey)
            };
            SetEncryptedApiKeyIfValid(qwen, qwenApiKey);
            defaultModels.Add(qwen);

            // Преднастроенные модели DeepSeek
            AIModel deepSeek = new()
            {
                Name = "DeepSeek",
                ModelIdentifier = "deepseek-chat",
                Provider = ModelProvider.DeepSeek,
                IsEnabled = !string.IsNullOrWhiteSpace(deepseekApiKey)
            };
            SetEncryptedApiKeyIfValid(deepSeek, deepseekApiKey);
            defaultModels.Add(deepSeek);

            // Заглушка для локальной модели
            AIModel localModel = new()
            {
                Name = "Локальная модель",
                Provider = ModelProvider.Local,
                ModelPath = "C:\\Path\\To\\Your\\Model.gguf",
                IsEnabled = false // Локальная модель выключена по умолчанию
            };
            defaultModels.Add(localModel);

            return defaultModels;
        }
    }
}