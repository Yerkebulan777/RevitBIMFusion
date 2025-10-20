using System.Diagnostics;
using System.Text;

namespace RevitUtils
{
    public static class RevitSafeParallel
    {
        public static void ForEach<T>(IEnumerable<T> source, Action<T> body, StringBuilder builder)
        {
            Stopwatch sw = Stopwatch.StartNew();

            try
            {
                ParallelOptions options = new()
                {
                    MaxDegreeOfParallelism = 4
                };

                _ = builder.AppendLine("🔄 Commencement of parallel operation");

                if (Parallel.ForEach(source, options, body).IsCompleted)
                {
                    _ = builder.AppendLine($"✅ Parallel operation complete: {sw.ElapsedMilliseconds} ms");
                }
            }
            catch (Exception ex)
            {
                _ = builder.AppendLine(ex.Message);
                throw;
            }
            finally
            {
                sw.Stop();
            }


        }

    }
}
