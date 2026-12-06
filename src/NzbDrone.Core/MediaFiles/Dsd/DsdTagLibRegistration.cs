using System;
using System.Collections.Generic;
using TagLib;

namespace NzbDrone.Core.MediaFiles.Dsd
{
    public static class DsdTagLibRegistration
    {
        private static readonly object SyncLock = new();

        private static readonly HashSet<string> DsfMimeTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "taglib/dsf",
            "audio/dsf",
            "audio/x-dsf",
            "sound/dsf",
            "application/x-dsf"
        };

        private static bool _registered;

        public static void EnsureRegistered()
        {
            if (_registered)
            {
                return;
            }

            lock (SyncLock)
            {
                if (_registered)
                {
                    return;
                }

                if (!FileTypes.AvailableTypes.ContainsKey("taglib/dff"))
                {
                    FileTypes.Register(typeof(DffFile));
                }

                TagLib.File.AddFileTypeResolver((abstraction, mimetype, style) =>
                {
                    if (mimetype != null && DsfMimeTypes.Contains(mimetype))
                    {
                        return new DsfFile(abstraction, style);
                    }

                    return null;
                });

                _registered = true;
            }
        }
    }
}
