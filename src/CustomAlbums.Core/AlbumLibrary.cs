using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace CustomAlbums.Core
{
    public sealed class AlbumLibrary
    {
        private readonly string root;
        private readonly MdmReadOptions options;
        public AlbumLibrary(string directory, MdmReadOptions? options = null)
        {
            root = Path.GetFullPath(directory ?? throw new ArgumentNullException(nameof(directory)));
            this.options = (options ?? new MdmReadOptions()).Snapshot();
            Directory.CreateDirectory(root);
        }

        public string RootDirectory => root;

        public string Import(Stream source) => Import(source, null);

        public string Import(Stream source, Action<MdmArchive>? inspect)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            var temporary = Path.Combine(root, ".import-" + Guid.NewGuid().ToString("N") + ".pending");
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    MdmArchive.CopyBounded(source, output, options.MaxArchiveBytes);
                    output.Flush(true);
                }

                string id;
                using (var archive = MdmArchive.Open(temporary, options))
                {
                    id = archive.Id;
                    inspect?.Invoke(archive);
                }
                var destination = Path.Combine(root, id + ".mdm");
                try
                {
                    File.Move(temporary, destination);
                }
                catch (IOException) when (File.Exists(destination))
                {
                    using (var existing = File.OpenRead(destination))
                    using (var sha = SHA256.Create())
                        if (existing.Length <= options.MaxArchiveBytes && BmsParser.Hex(sha.ComputeHash(existing)) == id)
                            return destination;
                    File.Replace(temporary, destination, null);
                }

                return destination;
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        public IEnumerable<string> EnumeratePaths() => Directory.EnumerateFiles(root, "*.mdm", SearchOption.TopDirectoryOnly);
    }
}
