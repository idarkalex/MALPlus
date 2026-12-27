using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using MALPlus.XShared.BL;
using SkiaSharp;

namespace MALPlus.Services;

public static class WrappedVideoExporter
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<string> ExportMp4Async(LocalStatsReport report, string audioStreamUrl = null)
    {
        if (report == null)
            return null;

#if ANDROID
        try
        {
            const int width = 1080;
            const int height = 1920;

            var skBitmaps = await WrappedSlideRenderer.RenderSlideBitmapsAsync(report, width, height).ConfigureAwait(false);
            if (skBitmaps.Count == 0)
                return null;

            var slidePaths = new List<string>();
            try
            {
                for (int i = 0; i < skBitmaps.Count; i++)
                {
                    var p = Path.Combine(FileSystem.CacheDirectory, $"wrapped_hd_frame_{i}.png");
                    using var img = SKImage.FromBitmap(skBitmaps[i]);
                    using var data = img.Encode(SKEncodedImageFormat.Png, 95);
                    using var fs = File.Create(p);
                    data.SaveTo(fs);
                    slidePaths.Add(p);
                }
            }
            finally
            {
                foreach (var b in skBitmaps) b?.Dispose();
            }

            string audioFile = null;
            if (!string.IsNullOrWhiteSpace(audioStreamUrl))
            {
                try
                {
                    var bytes = await Client.GetByteArrayAsync(audioStreamUrl).ConfigureAwait(false);
                    if (bytes != null && bytes.Length > 1024)
                    {
                        var ext = audioStreamUrl.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ? ".ogg" : ".webm";
                        audioFile = Path.Combine(FileSystem.CacheDirectory, "wrapped_bgm" + ext);
                        await File.WriteAllBytesAsync(audioFile, bytes).ConfigureAwait(false);
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Warn("WrappedVideo", "Audio download failed: " + ex.Message);
                    audioFile = null;
                }
            }

            var outMp4 = Path.Combine(FileSystem.CacheDirectory, $"malplus_wrapped_{report.Year}.mp4");
            if (File.Exists(outMp4))
                File.Delete(outMp4);

            await Task.Run(() => EncodeSlidesToMp4Android(slidePaths, audioFile, outMp4, width, height)).ConfigureAwait(false);
            return File.Exists(outMp4) ? outMp4 : null;
        }
        catch (Exception ex)
        {
            AppLog.Warn("WrappedVideo", "ExportMp4Async failed: " + ex.Message);
            return null;
        }
#else
        await Task.CompletedTask;
        return null;
#endif
    }

#if ANDROID
    private static void EncodeSlidesToMp4Android(List<string> slidePaths, string audioFile, string outMp4, int width, int height)
    {
        const int fps = 12;
        const int holdFrames = 30;      // 2.5s static per slide
        const int fadeFrames = 6;       // 0.5s crossfade transition
        int framesPerSlide = holdFrames + fadeFrames;
        long frameStepUs = 1_000_000L / fps;
        long totalDurationUs = slidePaths.Count * framesPerSlide * frameStepUs;

        var tempVideo = Path.Combine(FileSystem.CacheDirectory, "wrapped_vonly.mp4");
        if (File.Exists(tempVideo)) File.Delete(tempVideo);

        EncodeVideoOnly(slidePaths, tempVideo, width, height, fps, holdFrames, fadeFrames, frameStepUs);

        if (!File.Exists(tempVideo))
            return;

        if (!string.IsNullOrEmpty(audioFile) && File.Exists(audioFile))
        {
            var tempAudio = Path.Combine(FileSystem.CacheDirectory, "wrapped_aonly.mp4");
            if (File.Exists(tempAudio)) File.Delete(tempAudio);

            try
            {
                if (TranscodeAudioToAac(audioFile, tempAudio, totalDurationUs) && File.Exists(tempAudio))
                {
                    MuxVideoAndAudio(tempVideo, tempAudio, outMp4);
                    if (File.Exists(outMp4))
                        return;
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("WrappedVideo", "Audio mux failed, falling back to video-only: " + ex.Message);
            }
        }

        File.Copy(tempVideo, outMp4, overwrite: true);
    }

    private static void EncodeVideoOnly(
        List<string> slidePaths,
        string outPath,
        int width,
        int height,
        int fps,
        int holdFrames,
        int fadeFrames,
        long frameStepUs)
    {
        var vFormat = Android.Media.MediaFormat.CreateVideoFormat("video/avc", width, height);
        vFormat.SetInteger(Android.Media.MediaFormat.KeyColorFormat, (int)Android.Media.MediaCodecCapabilities.Formatsurface);
        vFormat.SetInteger(Android.Media.MediaFormat.KeyBitRate, 4_500_000);
        vFormat.SetInteger(Android.Media.MediaFormat.KeyFrameRate, fps);
        vFormat.SetInteger(Android.Media.MediaFormat.KeyIFrameInterval, 1);

        var vEncoder = Android.Media.MediaCodec.CreateEncoderByType("video/avc");
        vEncoder.Configure(vFormat, null, null, Android.Media.MediaCodecConfigFlags.Encode);
        var inputSurface = vEncoder.CreateInputSurface();
        vEncoder.Start();

        var muxer = new Android.Media.MediaMuxer(outPath, Android.Media.MuxerOutputType.Mpeg4);
        int videoTrackIndex = -1;
        bool muxerStarted = false;
        long outFrameIndex = 0;

        Android.Graphics.Bitmap cur = null;
        Android.Graphics.Bitmap next = null;

        try
        {
            var bufInfo = new Android.Media.MediaCodec.BufferInfo();
            using var fadePaint = new Android.Graphics.Paint { FilterBitmap = true };

            if (slidePaths.Count > 0)
                cur = Android.Graphics.BitmapFactory.DecodeFile(slidePaths[0]);

            for (int i = 0; i < slidePaths.Count; i++)
            {
                if (cur == null)
                    cur = Android.Graphics.BitmapFactory.DecodeFile(slidePaths[i]);
                next = (i + 1 < slidePaths.Count) ? Android.Graphics.BitmapFactory.DecodeFile(slidePaths[i + 1]) : null;
                if (cur == null)
                {
                    cur = next;
                    next = null;
                    continue;
                }

                // Hold phase
                for (int f = 0; f < holdFrames; f++)
                {
                    var canvas = inputSurface.LockCanvas(null);
                    try
                    {
                        canvas.DrawBitmap(cur, 0, 0, null);
                    }
                    finally
                    {
                        inputSurface.UnlockCanvasAndPost(canvas);
                    }
                    DrainVideoEncoder(vEncoder, muxer, bufInfo, ref videoTrackIndex, ref muxerStarted, false, ref outFrameIndex, frameStepUs);
                }

                // Crossfade phase into next slide
                int extraFrames = next != null ? fadeFrames : 6;
                for (int f = 0; f < extraFrames; f++)
                {
                    var canvas = inputSurface.LockCanvas(null);
                    try
                    {
                        canvas.DrawBitmap(cur, 0, 0, null);
                        if (next != null)
                        {
                            fadePaint.Alpha = (int)Math.Clamp(255.0 * (f + 1) / extraFrames, 0, 255);
                            canvas.DrawBitmap(next, 0, 0, fadePaint);
                        }
                    }
                    finally
                    {
                        inputSurface.UnlockCanvasAndPost(canvas);
                    }
                    DrainVideoEncoder(vEncoder, muxer, bufInfo, ref videoTrackIndex, ref muxerStarted, false, ref outFrameIndex, frameStepUs);
                }

                try { cur.Recycle(); cur.Dispose(); } catch { }
                cur = next;
                next = null;
            }

            vEncoder.SignalEndOfInputStream();
            DrainVideoEncoder(vEncoder, muxer, bufInfo, ref videoTrackIndex, ref muxerStarted, true, ref outFrameIndex, frameStepUs);
        }
        finally
        {
            if (cur != null) { try { cur.Recycle(); cur.Dispose(); } catch { } }
            if (next != null) { try { next.Recycle(); next.Dispose(); } catch { } }
            try { vEncoder.Stop(); } catch { }
            try { vEncoder.Release(); } catch { }
            try { inputSurface.Release(); } catch { }
            if (muxerStarted) { try { muxer.Stop(); } catch { } }
            try { muxer.Release(); } catch { }
        }
    }

    private static void DrainVideoEncoder(
        Android.Media.MediaCodec encoder,
        Android.Media.MediaMuxer muxer,
        Android.Media.MediaCodec.BufferInfo bufInfo,
        ref int trackIndex,
        ref bool muxerStarted,
        bool endOfStream,
        ref long outFrameIndex,
        long frameStepUs)
    {
        const int timeoutUs = 10_000;
        while (true)
        {
            int status = encoder.DequeueOutputBuffer(bufInfo, timeoutUs);
            if (status == (int)Android.Media.MediaCodecInfoState.TryAgainLater)
            {
                if (!endOfStream) break;
            }
            else if (status == (int)Android.Media.MediaCodecInfoState.OutputFormatChanged)
            {
                if (!muxerStarted)
                {
                    trackIndex = muxer.AddTrack(encoder.OutputFormat);
                    muxer.Start();
                    muxerStarted = true;
                }
            }
            else if (status >= 0)
            {
                var encoded = encoder.GetOutputBuffer(status);
                if (encoded != null && bufInfo.Size > 0 && (bufInfo.Flags & Android.Media.MediaCodecBufferFlags.CodecConfig) == 0 && muxerStarted)
                {
                    bufInfo.PresentationTimeUs = outFrameIndex * frameStepUs;
                    outFrameIndex++;
                    encoded.Position(bufInfo.Offset);
                    encoded.Limit(bufInfo.Offset + bufInfo.Size);
                    muxer.WriteSampleData(trackIndex, encoded, bufInfo);
                }
                encoder.ReleaseOutputBuffer(status, false);
                if ((bufInfo.Flags & Android.Media.MediaCodecBufferFlags.EndOfStream) != 0)
                    break;
            }
        }
    }

    private static bool TranscodeAudioToAac(string inputPath, string outAudioMp4, long maxDurationUs)
    {
        var extractor = new Android.Media.MediaExtractor();
        extractor.SetDataSource(inputPath);
        int audioTrack = -1;
        Android.Media.MediaFormat inFormat = null;
        for (int i = 0; i < extractor.TrackCount; i++)
        {
            var fmt = extractor.GetTrackFormat(i);
            var mime = fmt.GetString(Android.Media.MediaFormat.KeyMime);
            if (!string.IsNullOrEmpty(mime) && mime.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
            {
                audioTrack = i;
                inFormat = fmt;
                break;
            }
        }
        if (audioTrack < 0 || inFormat == null)
        {
            extractor.Release();
            return false;
        }

        extractor.SelectTrack(audioTrack);
        var inMime = inFormat.GetString(Android.Media.MediaFormat.KeyMime);
        var sampleRate = inFormat.ContainsKey(Android.Media.MediaFormat.KeySampleRate)
            ? inFormat.GetInteger(Android.Media.MediaFormat.KeySampleRate) : 48000;
        var channels = inFormat.ContainsKey(Android.Media.MediaFormat.KeyChannelCount)
            ? inFormat.GetInteger(Android.Media.MediaFormat.KeyChannelCount) : 2;

        var decoder = Android.Media.MediaCodec.CreateDecoderByType(inMime);
        decoder.Configure(inFormat, null, null, 0);
        decoder.Start();

        var aacFormat = Android.Media.MediaFormat.CreateAudioFormat("audio/mp4a-latm", sampleRate, channels);
        aacFormat.SetInteger(Android.Media.MediaFormat.KeyBitRate, 128_000);
        aacFormat.SetInteger(Android.Media.MediaFormat.KeyAacProfile, (int)Android.Media.MediaCodecProfileType.Aacobjectlc);
        var encoder = Android.Media.MediaCodec.CreateEncoderByType("audio/mp4a-latm");
        encoder.Configure(aacFormat, null, null, Android.Media.MediaCodecConfigFlags.Encode);
        encoder.Start();

        var muxer = new Android.Media.MediaMuxer(outAudioMp4, Android.Media.MuxerOutputType.Mpeg4);
        int outTrack = -1;
        bool muxerStarted = false;
        bool inputDone = false;
        bool decodeDone = false;
        var decInfo = new Android.Media.MediaCodec.BufferInfo();
        var encInfo = new Android.Media.MediaCodec.BufferInfo();

        byte[] pcmScratch = null;
        int eosRetryCount = 0;
        bool eosQueued = false;
        try
        {
            while (true)
            {
                if (!inputDone)
                {
                    int inIdx = decoder.DequeueInputBuffer(5000);
                    if (inIdx >= 0)
                    {
                        var buf = decoder.GetInputBuffer(inIdx);
                        int size = extractor.ReadSampleData(buf, 0);
                        long pts = extractor.SampleTime;
                        if (size < 0 || pts > maxDurationUs)
                        {
                            decoder.QueueInputBuffer(inIdx, 0, 0, 0, Android.Media.MediaCodecBufferFlags.EndOfStream);
                            inputDone = true;
                        }
                        else
                        {
                            decoder.QueueInputBuffer(inIdx, 0, size, pts, 0);
                            extractor.Advance();
                        }
                    }
                }

                if (!decodeDone)
                {
                    int decIdx = decoder.DequeueOutputBuffer(decInfo, 5000);
                    if (decIdx >= 0)
                    {
                        var pcmBuf = decoder.GetOutputBuffer(decIdx);
                        if (pcmBuf != null && decInfo.Size > 0)
                        {
                            pcmBuf.Position(decInfo.Offset);
                            pcmBuf.Limit(decInfo.Offset + decInfo.Size);
                            int encInIdx = encoder.DequeueInputBuffer(10_000);
                            if (encInIdx >= 0)
                            {
                                var encInBuf = encoder.GetInputBuffer(encInIdx);
                                encInBuf.Clear();
                                int copyLen = Math.Min(decInfo.Size, encInBuf.Remaining());
                                if (pcmScratch == null || pcmScratch.Length < copyLen)
                                    pcmScratch = new byte[copyLen];
                                pcmBuf.Get(pcmScratch, 0, copyLen);
                                encInBuf.Put(pcmScratch, 0, copyLen);
                                encoder.QueueInputBuffer(encInIdx, 0, copyLen, decInfo.PresentationTimeUs, 0);
                            }
                        }
                        decoder.ReleaseOutputBuffer(decIdx, false);
                        if ((decInfo.Flags & Android.Media.MediaCodecBufferFlags.EndOfStream) != 0)
                            decodeDone = true;
                    }
                }
                else if (!eosQueued)
                {
                    int encInIdx = encoder.DequeueInputBuffer(10_000);
                    if (encInIdx >= 0)
                    {
                        encoder.QueueInputBuffer(encInIdx, 0, 0, 0, Android.Media.MediaCodecBufferFlags.EndOfStream);
                        eosQueued = true;
                    }
                    else if (++eosRetryCount > 100)
                    {
                        break; // Avoid spinning forever if encoder refuses EOS input.
                    }
                }

                int encOut = encoder.DequeueOutputBuffer(encInfo, 5000);
                if (encOut == (int)Android.Media.MediaCodecInfoState.OutputFormatChanged && !muxerStarted)
                {
                    outTrack = muxer.AddTrack(encoder.OutputFormat);
                    muxer.Start();
                    muxerStarted = true;
                }
                else if (encOut >= 0)
                {
                    var aacBuf = encoder.GetOutputBuffer(encOut);
                    if (aacBuf != null && encInfo.Size > 0 && (encInfo.Flags & Android.Media.MediaCodecBufferFlags.CodecConfig) == 0 && muxerStarted)
                    {
                        aacBuf.Position(encInfo.Offset);
                        aacBuf.Limit(encInfo.Offset + encInfo.Size);
                        muxer.WriteSampleData(outTrack, aacBuf, encInfo);
                    }
                    encoder.ReleaseOutputBuffer(encOut, false);
                    if ((encInfo.Flags & Android.Media.MediaCodecBufferFlags.EndOfStream) != 0)
                        break;
                }
            }
            return muxerStarted;
        }
        finally
        {
            try { extractor.Release(); } catch { }
            try { decoder.Stop(); decoder.Release(); } catch { }
            try { encoder.Stop(); encoder.Release(); } catch { }
            if (muxerStarted) { try { muxer.Stop(); } catch { } }
            try { muxer.Release(); } catch { }
        }
    }

    private static void MuxVideoAndAudio(string videoMp4, string audioMp4, string outMp4)
    {
        var vExt = new Android.Media.MediaExtractor();
        var aExt = new Android.Media.MediaExtractor();
        vExt.SetDataSource(videoMp4);
        aExt.SetDataSource(audioMp4);
        vExt.SelectTrack(0);
        aExt.SelectTrack(0);

        var muxer = new Android.Media.MediaMuxer(outMp4, Android.Media.MuxerOutputType.Mpeg4);
        int vTrack = muxer.AddTrack(vExt.GetTrackFormat(0));
        int aTrack = muxer.AddTrack(aExt.GetTrackFormat(0));
        muxer.Start();

        try
        {
            var buf = Java.Nio.ByteBuffer.Allocate(256 * 1024);
            var info = new Android.Media.MediaCodec.BufferInfo();

            while (true)
            {
                int sz = vExt.ReadSampleData(buf, 0);
                if (sz < 0) break;
                info.Offset = 0;
                info.Size = sz;
                info.PresentationTimeUs = vExt.SampleTime;
                info.Flags = (Android.Media.MediaCodecBufferFlags)(int)vExt.SampleFlags;
                muxer.WriteSampleData(vTrack, buf, info);
                vExt.Advance();
            }

            while (true)
            {
                int sz = aExt.ReadSampleData(buf, 0);
                if (sz < 0) break;
                info.Offset = 0;
                info.Size = sz;
                info.PresentationTimeUs = aExt.SampleTime;
                info.Flags = (Android.Media.MediaCodecBufferFlags)(int)aExt.SampleFlags;
                muxer.WriteSampleData(aTrack, buf, info);
                aExt.Advance();
            }
        }
        finally
        {
            try { vExt.Release(); } catch { }
            try { aExt.Release(); } catch { }
            try { muxer.Stop(); muxer.Release(); } catch { }
        }
    }
#endif
}
