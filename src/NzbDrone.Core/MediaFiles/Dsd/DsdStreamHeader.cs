using System;
using TagLib;

namespace NzbDrone.Core.MediaFiles.Dsd
{
    public sealed class DsdStreamHeader : IAudioCodec, ILosslessAudioCodec
    {
        public DsdStreamHeader(string description,
                               TimeSpan duration,
                               int audioBitrate,
                               int audioSampleRate,
                               int audioChannels,
                               int bitsPerSample = 1)
        {
            Description = description;
            Duration = duration;
            AudioBitrate = audioBitrate;
            AudioSampleRate = audioSampleRate;
            AudioChannels = audioChannels;
            BitsPerSample = bitsPerSample;
        }

        public TimeSpan Duration { get; }
        public MediaTypes MediaTypes => MediaTypes.Audio;
        public string Description { get; }
        public int AudioBitrate { get; }
        public int AudioSampleRate { get; }
        public int AudioChannels { get; }
        public int BitsPerSample { get; }
    }
}
