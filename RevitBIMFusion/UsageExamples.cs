using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NLog.Targets;
using RevitBIMFusion.Config;

namespace RevitBIMFusion
{
    /// <summary>
    /// Простые примеры использования инфраструктуры логирования.
    /// </summary>
    public class UsageExamples
    {
        /// <summary>
        /// Пример 1: Базовая настройка с логированием в файл по умолчанию.
        /// </summary>
        public void Example1_BasicSetup()
        {
            var services = new ServiceCollection();

            // Добавить логирование с конфигурацией по умолчанию
            services.AddNLogLogging();

            // Зарегистрировать ваши сервисы
            services.AddTransient<MyCommand>();

            // Построить и использовать
            var serviceProvider = services.BuildServiceProvider();
            var command = serviceProvider.GetRequiredService<MyCommand>();
            command.Execute();
        }

        /// <summary>
        /// Пример 2: Пользовательский каталог логов.
        /// </summary>
        public void Example2_CustomLogDirectory()
        {
            var services = new ServiceCollection();

            // Логи будут в C:\MyLogs
            services.AddNLogLogging(@"C:\MyLogs");

            services.AddTransient<MyCommand>();
            var serviceProvider = services.BuildServiceProvider();

            var logger = serviceProvider.GetRequiredService<ILogger<UsageExamples>>();
            logger.LogInformation("Приложение запущено");
        }

        /// <summary>
        /// Пример 3: Пользовательская конфигурация NLog (консоль + файл).
        /// </summary>
        public void Example3_CustomConfiguration()
        {
            var services = new ServiceCollection();

            services.AddNLogLogging(config =>
            {
                // Цель логирования в файл
                var fileTarget = new FileTarget("file")
                {
                    FileName = @"C:\Logs\app.log",
                    Layout = "${longdate} ${level} ${message}"
                };
                config.AddTarget(fileTarget);
                config.AddRule(NLog.LogLevel.Info, NLog.LogLevel.Fatal, fileTarget);

                // Цель логирования в консоль
                var consoleTarget = new ConsoleTarget("console")
                {
                    Layout = "${time} ${level} ${message}"
                };
                config.AddTarget(consoleTarget);
                config.AddRule(NLog.LogLevel.Debug, NLog.LogLevel.Fatal, consoleTarget);
            });

            var serviceProvider = services.BuildServiceProvider();
            var logger = serviceProvider.GetRequiredService<ILogger<UsageExamples>>();

            logger.LogInformation("Это логируется как в файл, так и в консоль");
        }

        /// <summary>
        /// Пример 4: Структурированное логирование с параметрами.
        /// </summary>
        public void Example4_StructuredLogging()
        {
            var services = new ServiceCollection();
            services.AddNLogLogging();
            var serviceProvider = services.BuildServiceProvider();

            var logger = serviceProvider.GetRequiredService<ILogger<UsageExamples>>();

            // ✅ Хорошо - структурировано, доступно для поиска
            logger.LogInformation(
                "Пользователь {UserId} создал элемент {ElementId} в {Category}",
                12345, 67890, "Стены");

            // ❌ Плохо - конкатенация строк
            // logger.LogInformation($"Пользователь {userId} создал элемент {elementId}");
        }

        /// <summary>
        /// Пример 5: Измерение продолжительности операции.
        /// </summary>
        public void Example5_ManualTiming()
        {
            var services = new ServiceCollection();
            services.AddNLogLogging();
            var serviceProvider = services.BuildServiceProvider();

            var logger = serviceProvider.GetRequiredService<ILogger<UsageExamples>>();

            // Ручной хронометраж с явными логами начала и конца
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            logger.LogInformation("Начало: Обработка 1000 элементов");

            // Ваш код здесь
            System.Threading.Thread.Sleep(500);

            stopwatch.Stop();
            logger.LogInformation("Конец: Обработка 1000 элементов (Длительность: {Duration}мс)", stopwatch.ElapsedMilliseconds);
            // Вывод:
            // Начало: Обработка 1000 элементов
            // Конец: Обработка 1000 элементов (Длительность: 501мс)
        }

        /// <summary>
        /// Пример 6: Логирование исключений.
        /// </summary>
        public void Example6_ExceptionLogging()
        {
            var services = new ServiceCollection();
            services.AddNLogLogging();
            var serviceProvider = services.BuildServiceProvider();

            var logger = serviceProvider.GetRequiredService<ILogger<UsageExamples>>();

            try
            {
                throw new InvalidOperationException("Что-то пошло не так");
            }
            catch (Exception ex)
            {
                // Логировать исключение с контекстом
                logger.LogError(ex, "Ошибка обработки элемента {ElementId}", 12345);
            }
        }
    }

    /// <summary>
    /// Пример сервиса, использующего внедрение зависимостей.
    /// </summary>
    public class MyCommand
    {
        private readonly ILogger<MyCommand> _logger;

        // Внедрение через конструктор - DI автоматически предоставляет логгер
        public MyCommand(ILogger<MyCommand> logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public void Execute()
        {
            _logger.LogInformation("Выполнение команды");

            try
            {
                var stopwatch = System.Diagnostics.Stopwatch.StartNew();
                _logger.LogInformation("Начало: Выполнение команды");

                // Логика вашей команды
                _logger.LogDebug("Обработка шага 1");
                System.Threading.Thread.Sleep(100);

                _logger.LogDebug("Обработка шага 2");
                System.Threading.Thread.Sleep(100);

                _logger.LogInformation("Команда успешно выполнена");

                stopwatch.Stop();

                _logger.LogInformation("Конец: Выполнение команды (Длительность: {Duration}мс)", stopwatch.ElapsedMilliseconds);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Выполнение команды не удалось");
                throw;
            }
        }
    }
}
