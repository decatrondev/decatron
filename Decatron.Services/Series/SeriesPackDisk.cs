using System;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Configuration;

namespace Decatron.Services.Series
{
    /// <summary>La carpeta de los modpacks propios. Privada: solo se descargan con permiso, nunca por una dirección pública.</summary>
    public static class SeriesPackDisk
    {
        private static string Root(IConfiguration c) => c["Series:PacksPath"] ?? "/var/www/html/decatron/series-packs";
        public static string Folder(IConfiguration c, long seriesId) => Path.Combine(Root(c), seriesId.ToString());
        public static string PathOf(IConfiguration c, long seriesId, string file) => Path.Combine(Folder(c, seriesId), Path.GetFileName(file));
        /// <summary>Lo que se está subiendo. Uno por serie a la vez.</summary>
        public static string PartPath(IConfiguration c, long seriesId, Guid upload) => Path.Combine(Folder(c, seriesId), $"{upload:N}.part");

        /// <summary>Con poco espacio en el servidor se dejan de recibir modpacks, para que no se detenga todo lo demás.</summary>
        public static bool IsFull(IConfiguration c)
        {
            Directory.CreateDirectory(Root(c));
            return new DriveInfo(Root(c)).AvailableFreeSpace < c.GetValue("Series:MinFreeGb", 5.0) * 1024 * 1024 * 1024;
        }

        /// <summary>Empieza una subida: borra las que quedaron a medias en esta serie.</summary>
        public static void Begin(IConfiguration c, long seriesId)
        {
            var dir = Directory.CreateDirectory(Folder(c, seriesId));
            foreach (var f in dir.GetFiles("*.part").ToList()) f.Delete();
        }
    }
}
