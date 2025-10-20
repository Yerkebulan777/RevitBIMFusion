using System.Diagnostics;

namespace AIModelManager.Helpers
{
    public static class TokenCounters
    {
        public static int EstimateTokenCount(string? text, string provider)
        {
            if (!string.IsNullOrEmpty(text))
            {
                int len = text!.Length;
                Debug.WriteLine($"Estimating tokens for provider: {provider}");
                return Math.Max(1, (int)Math.Ceiling(len / 4.0));
            }

            return 0;
        }
    }
}
