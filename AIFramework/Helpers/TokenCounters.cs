using System;
using System.Diagnostics;

namespace AIFramework.Helpers
{
    /// <summary>
    /// Helper class for estimating token counts for AI models.
    /// Uses a simple heuristic: approximately 4 characters per token.
    /// </summary>
    public static class TokenCounters
    {
        /// <summary>
        /// Estimates the token count for a given text string.
        /// Uses the approximation that one token ≈ 4 characters.
        /// </summary>
        /// <param name="text">The text to estimate token count for.</param>
        /// <param name="provider">The AI provider name (used for logging/debugging purposes).</param>
        /// <returns>The estimated token count. Minimum value is 1.</returns>
        public static int EstimateTokenCount(string? text, string provider)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            // After IsNullOrEmpty check, text is guaranteed to be non-null and non-empty
            int len = text!.Length;
            Debug.WriteLine($"Estimating tokens for provider: {provider}, text length: {len}");

            // Estimate: 1 token ≈ 4 characters
            return Math.Max(1, (int)Math.Ceiling(len / 4.0));
        }

        /// <summary>
        /// Estimates the token count for a given text string without provider logging.
        /// </summary>
        /// <param name="text">The text to estimate token count for.</param>
        /// <returns>The estimated token count. Minimum value is 1.</returns>
        public static int EstimateTokenCount(string? text)
        {
            return EstimateTokenCount(text, string.Empty);
        }
    }
}
