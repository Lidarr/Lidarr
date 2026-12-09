using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;
using System.Text.Json;
using NLog;
using NzbDrone.Common.Instrumentation;
using NzbDrone.Core.Music;

namespace NzbDrone.Core.Datastore.Converters
{
    public class LinksConverter : EmbeddedDocumentConverter<List<Links>>
    {
        private static readonly Logger Logger = NzbDroneLogger.GetLogger(typeof(LinksConverter));

        public override void SetValue(IDbDataParameter parameter, List<Links> value)
        {
            if (value == null)
            {
                base.SetValue(parameter, null);
                return;
            }

            var sanitizedLinks = value.Select(l => l == null
                    ? null
                    : new Links
                    {
                        Name = Sanitize(l.Name),
                        Url = Sanitize(l.Url)
                    })
                .ToList();

            base.SetValue(parameter, sanitizedLinks);
        }

        public override List<Links> Parse(object value)
        {
            try
            {
                return base.Parse(value) ?? new List<Links>();
            }
            catch (JsonException ex)
            {
                Logger.Warn(ex, "Unable to deserialize links metadata; using an empty list");
                return new List<Links>();
            }
        }

        private static string Sanitize(string value)
        {
            if (value == null)
            {
                return null;
            }

            var builder = new StringBuilder(value.Length);

            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];

                if (char.IsControl(c) || char.IsLowSurrogate(c))
                {
                    continue;
                }

                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                    {
                        builder.Append(c);
                        builder.Append(value[++i]);
                    }

                    continue;
                }

                builder.Append(c);
            }

            return builder.ToString();
        }
    }
}
