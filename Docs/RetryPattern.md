# Паттерн Retry с экспоненциальной задержкой

> **Статус: предложение, не реализовано (отложено).**
> Описание текущего кода (`FileValidator.VerifyFileWithRetry`, синхронный `Thread.Sleep` с фиксированной задержкой) актуально.
> Экспоненциальный backoff из этого документа в код не внедрён.
> **Решение:** после анализа (см. [Performance.md — Async/Await and Revit Thread Context](Performance.md#51-asyncawait-and-revit-thread-context)) принято оставить синхронный `Thread.Sleep` с фиксированной задержкой.
>
> **Причины:** 1) Propagation async через 5+ слоёв pipeline не оправдывает замену bounded synchronous wait. 2) Revit pipeline остаётся синхронным. 3) `FileValidator` не содержит Revit API вызовов — `Thread.Sleep` безопасен.
>
> Если в будущем pipeline станет нативно асинхронным (не-Revit бэкенд), экспоненциальный backoff будет полезен как ready-made решение.

## Что это такое?

**Retry с экспоненциальной задержкой (Exponential Backoff)** — это стратегия повторных попыток выполнения операции, при которой интервал между попытками увеличивается экспоненциально.

### Базовая формула

```
delay = baseDelay * (multiplier ^ attemptNumber) + randomJitter
```

Где:
- `baseDelay` — начальная задержка (например, 100 мс)
- `multiplier` — множитель (обычно 2)
- `attemptNumber` — номер попытки (0, 1, 2, ...)
- `randomJitter` — случайная добавка для предотвращения синхронизации запросов

## Почему это лучше фиксированной задержки?

### Проблема фиксированной задержки (Thread.Sleep)

В текущем коде `FileValidator.VerifyFileWithRetry` использует фиксированную задержку:

```csharp
for (int attempt = 1; attempt <= retries; attempt++)
{
    // ... проверка файла ...
    
    if (attempt < retries)
    {
        Thread.Sleep(delayMs); // Фиксированная задержка 100 мс
    }
}
```

**Недостатки:**

| Проблема | Описание |
|----------|----------|
| **Каскадные сбои** | Если сервис временно перегружен, все клиенты повторяют попытки одновременно |
| **Неэффективность** | Короткая задержка может быть недостаточной для восстановления сервиса |
| **Избыточная нагрузка** | Длинная задержка приводит к ненужному ожиданию при быстрых сбоях |
| **Отсутствие адаптивности** | Не учитывает характер ошибки или состояние системы |

### Преимущества экспоненциальной задержки

1. **Адаптивность** — быстро реагирует на временные сбои, даёт больше времени на восстановление при серьёзных проблемах

2. **Снижение нагрузки** — уменьшает частоту запросов к проблемному ресурсу

3. **Предотвращение синхронизации** — случайная добавка (jitter) предотвращает одновременные повторные попытки от множества клиентов

4. **Баланс** — оптимальное соотношение между скоростью реакции и стабильностью системы

## Пример реализации

### Базовая версия

```csharp
public static async Task<T?> ExecuteWithRetryAsync<T>(
    Func<Task<T>> operation,
    int maxRetries = 5,
    double baseDelayMs = 100,
    double multiplier = 2.0,
    double maxDelayMs = 10000,
    CancellationToken ct = default)
{
    var random = new Random();
    
    for (int attempt = 0; attempt <= maxRetries; attempt++)
    {
        try
        {
            return await operation();
        }
        catch (Exception ex) when (IsTransientException(ex) && attempt < maxRetries)
        {
            double delay = Math.Min(
                baseDelayMs * Math.Pow(multiplier, attempt),
                maxDelayMs);
            
            // Добавляем jitter (±20%)
            double jitter = delay * 0.2 * (random.NextDouble() * 2 - 1);
            delay += jitter;
            
            await Task.Delay((int)delay, ct);
        }
    }
    
    return default;
}

private static bool IsTransientException(Exception ex) =>
    ex is IOException 
       or TimeoutException 
       or HttpRequestException { StatusCode: >= 500 };
```

### Пример использования для FileValidator

```csharp
public static async Task<bool> VerifyFileWithRetryAsync(
    string filePath, 
    ILogger? logger = null,
    int maxRetries = 5,
    double baseDelayMs = 100,
    CancellationToken ct = default)
{
    var random = new Random();
    
    for (int attempt = 0; attempt <= maxRetries; attempt++)
    {
        ct.ThrowIfCancellationRequested();
        
        if (File.Exists(filePath))
        {
            try
            {
                using FileStream fs = new(filePath, FileMode.Open, FileAccess.Read, FileShare.None);
                if (fs.Length > 0)
                {
                    logger?.LogDebug("File verified after {Attempt} attempts", attempt + 1);
                    return true;
                }
            }
            catch (IOException)
            {
                // Файл заблокирован — продолжаем попытки
            }
        }
        
        if (attempt < maxRetries)
        {
            // Экспоненциальная задержка: 100ms, 200ms, 400ms, 800ms, 1600ms
            double delay = baseDelayMs * Math.Pow(2, attempt);
            
            // Добавляем jitter ±20% для предотвращения синхронизации
            double jitter = delay * 0.2 * (random.NextDouble() * 2 - 1);
            delay += jitter;
            
            logger?.LogDebug("File not ready, retrying in {Delay:F0}ms (attempt {Attempt}/{Max})", 
                delay, attempt + 1, maxRetries);
            
            await Task.Delay((int)delay, ct);
        }
    }
    
    logger?.LogWarning("File not found after {Retries} retries: {Path}", maxRetries, filePath);
    return false;
}
```

## Сравнение подходов

| Параметр | Фиксированная задержка | Экспоненциальная задержка |
|----------|----------------------|--------------------------|
| **Первая попытка** | 100 мс | 100 мс |
| **Вторая попытка** | 100 мс | 200 мс |
| **Третья попытка** | 100 мс | 400 мс |
| **Четвёртая попытка** | 100 мс | 800 мс |
| **Пятая попытка** | 100 мс | 1600 мс |
| **Общее время (5 попыток)** | 400 мс | ~3100 мс |
| **Нагрузка на систему** | Высокая при длительных сбоях | Адаптивная |
| **Вероятность успеха** | Ниже при длительных сбоях | Выше благодаря адаптивности |

## Когда использовать?

### Подходит для:

✅ Временные сбои сети  
✅ Блокировки файлов (ожидание освобождения)  
✅ Переполненные очереди сообщений  
✅ Таймауты внешних сервисов  
✅ Конфликты доступа к ресурсам  

### Не подходит для:

❌ Постоянные ошибки (нет смысла повторять)  
❌ Ошибки валидации данных  
❌ Ошибки аутентификации/авторизации  
❌ Логические ошибки приложения  

## Рекомендации по внедрению

1. **Определите транзие́нтные ошибки** — чётко классифицируйте, какие исключения都值得 повторной попытки

2. **Установите лимиты**:
   - Максимальное количество попыток (обычно 3-7)
   - Максимальная задержка (чтобы не ждать слишком долго)
   - Общий таймаут операции

3. **Добавьте логирование** — фиксируйте количество попыток и задержки для анализа

4. **Используйте CancellationToken** — позволяйте отменять длительные операции

5. **Тестируйте** — проверяйте поведение при различных сценариях сбоев

## Библиотеки для реализации

Готовые реализации паттерна:

- **Polly** (.NET) — наиболее популярная библиотека для resilience
  ```csharp
  var retryPolicy = Policy
      .Handle<IOException>()
      .WaitAndRetryAsync(5, attempt => 
          TimeSpan.FromMilliseconds(100 * Math.Pow(2, attempt)));
  ```

- **Microsoft.Extensions.Http.Resilience** — для HTTP-запросов

- **System.Threading.Channels** — для работы с очередями

## Ссылки

- [Microsoft: Transient Fault Handling](https://learn.microsoft.com/en-us/azure/architecture/best-practices/transient-faults)
- [Polly Documentation](https://www.pollydocs.org/)
- [Exponential Backoff (AWS)](https://aws.amazon.com/ru/blogs/architecture/exponential-backoff-and-jitter/)
