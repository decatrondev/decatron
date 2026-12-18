using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Decatron.Core.Functions
{
    /// <summary>
    /// Elige personas al azar de la lista del chat sin repetir. Si se piden más personas de las
    /// que hay, los lugares que sobran repiten a alguien ya elegido (sin avisos en el chat).
    /// </summary>
    public static class RandomUserPicker
    {
        public static async Task<List<string>> PickAsync(
            IReadOnlyList<string> pool, int count, Func<string, Task<bool>> isExcluded, Random rng)
        {
            var picked = new List<string>();
            if (count <= 0 || pool.Count == 0) return picked;

            // Copia barajada sobre la marcha: se saca un índice al azar y se cambia por el último,
            // así cada persona se revisa una sola vez y solo se consulta la lista de bots de las elegidas.
            var candidates = new List<string>(pool);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var remaining = candidates.Count;
            while (picked.Count < count && remaining > 0)
            {
                var i = rng.Next(remaining);
                var login = candidates[i];
                candidates[i] = candidates[remaining - 1];
                remaining--;

                if (string.IsNullOrWhiteSpace(login) || !seen.Add(login)) continue;
                if (await isExcluded(login)) continue;
                picked.Add(login);
            }

            if (picked.Count == 0) return picked;

            var distinct = picked.Count;
            while (picked.Count < count)
                picked.Add(picked[rng.Next(distinct)]);

            return picked;
        }
    }
}
