using System.Diagnostics;

namespace AIAssistant.Helpers
{
    public static class TokenCounters
    {
        public static int EstimateTokenCount(string? text, string _provider)
        {
            if (!string.IsNullOrEmpty(text))
            {
                int len = text!.Length;
                Debug.WriteLine(_provider);
                return Math.Max(1, (int)Math.Ceiling(len / 4.0));
            }

            return 0;
        }
    }
}

