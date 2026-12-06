using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Maui.Graphics;
using AnimeEpisode = MALPlus.Models.Models.Anime.AnimeEpisode;

namespace MALPlus.Controls
{
    /// <summary>
    ///     Draws an animestats-style episode score curve (1–5 scale) for a list of episodes.
    ///     Supports tap hit-testing to inspect individual episode history.
    /// </summary>
    public sealed class EpisodeScoreChartDrawable : IDrawable
    {
        private readonly List<(float X, float Y, AnimeEpisode Episode)> _points = new();
        private IReadOnlyList<AnimeEpisode> _episodes = Array.Empty<AnimeEpisode>();

        public void SetEpisodes(IReadOnlyList<AnimeEpisode> episodes)
        {
            _episodes = episodes ?? Array.Empty<AnimeEpisode>();
        }

        public AnimeEpisode HitTest(float x, float y, float maxDistance = 28f)
        {
            AnimeEpisode best = null;
            var bestDist = maxDistance * maxDistance;
            foreach (var pt in _points)
            {
                var dx = pt.X - x;
                var dy = pt.Y - y;
                var distSq = dx * dx + dy * dy;
                if (distSq <= bestDist)
                {
                    bestDist = distSq;
                    best = pt.Episode;
                }
            }
            return best;
        }

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            _points.Clear();

            var scored = _episodes
                .Where(e => e != null && e.HasScore)
                .OrderBy(e => e.EpisodeId)
                .ToList();

            if (scored.Count < 2 || dirtyRect.Width < 40 || dirtyRect.Height < 40)
                return;

            const float leftPad = 34f;
            const float rightPad = 12f;
            const float topPad = 12f;
            const float bottomPad = 20f;

            var plotW = dirtyRect.Width - leftPad - rightPad;
            var plotH = dirtyRect.Height - topPad - bottomPad;
            if (plotW <= 10 || plotH <= 10)
                return;

            var rawMin = scored.Min(e => e.Score!.Value);
            var rawMax = scored.Max(e => e.Score!.Value);

            // Frame the Y axis tightly around the actual episode scores so 4.1 vs 4.8 reads clearly.
            var minY = Math.Max(1.0, Math.Floor((rawMin - 0.15) * 10.0) / 10.0);
            var maxY = Math.Min(5.0, Math.Ceiling((rawMax + 0.10) * 10.0) / 10.0);
            if (maxY - minY < 0.4)
            {
                minY = Math.Max(1.0, maxY - 0.4);
                if (maxY - minY < 0.4)
                    maxY = Math.Min(5.0, minY + 0.4);
            }

            // Horizontal gridlines (min, mid, max)
            var midY = (minY + maxY) / 2.0;
            double[] ticks = { maxY, midY, minY };
            canvas.FontSize = 9.5f;
            canvas.FontColor = Color.FromArgb("#80FFFFFF");

            foreach (var tick in ticks)
            {
                var norm = (float)((tick - minY) / (maxY - minY));
                var y = topPad + plotH * (1f - norm);

                canvas.StrokeColor = Color.FromArgb("#1AFFFFFF");
                canvas.StrokeSize = 1f;
                canvas.DrawLine(leftPad, y, leftPad + plotW, y);

                canvas.DrawString(
                    tick.ToString("0.0", CultureInfo.InvariantCulture),
                    0, y - 7f, leftPad - 5f, 14f,
                    HorizontalAlignment.Right, VerticalAlignment.Center);
            }

            // Compute coordinates
            var minEp = scored[0].EpisodeId;
            var maxEp = scored[^1].EpisodeId;
            var epSpan = Math.Max(1L, maxEp - minEp);

            var avgScore = scored.Average(e => e.Score!.Value);
            var avgNorm = (float)((avgScore - minY) / (maxY - minY));
            var avgY = topPad + plotH * (1f - avgNorm);
            canvas.StrokeColor = Color.FromArgb("#4093C5FD");
            canvas.StrokeSize = 1f;
            canvas.StrokeDashPattern = new float[] { 4, 4 };
            canvas.DrawLine(leftPad, avgY, leftPad + plotW, avgY);
            canvas.StrokeDashPattern = null;

            var peakEp = scored.OrderByDescending(e => e.Score!.Value).First();

            for (var i = 0; i < scored.Count; i++)
            {
                var ep = scored[i];
                var xNorm = scored.Count == 1
                    ? 0.5f
                    : (float)(ep.EpisodeId - minEp) / epSpan;
                var yNorm = (float)((ep.Score!.Value - minY) / (maxY - minY));

                var x = leftPad + xNorm * plotW;
                var y = topPad + plotH * (1f - yNorm);
                _points.Add((x, y, ep));
            }

            // Area fill under curve
            var fillPath = new PathF();
            fillPath.MoveTo(_points[0].X, topPad + plotH);
            foreach (var pt in _points)
                fillPath.LineTo(pt.X, pt.Y);
            fillPath.LineTo(_points[^1].X, topPad + plotH);
            fillPath.Close();

            canvas.FillColor = Color.FromArgb("#260066FF");
            canvas.FillPath(fillPath);

            // Curve stroke
            var linePath = new PathF();
            linePath.MoveTo(_points[0].X, _points[0].Y);
            for (var i = 1; i < _points.Count; i++)
                linePath.LineTo(_points[i].X, _points[i].Y);

            canvas.StrokeColor = Color.FromArgb("#3B82F6");
            canvas.StrokeSize = 2f;
            canvas.DrawPath(linePath);

            // Episode dots colored by score tier
            (float X, float Y, AnimeEpisode Episode)? peakPt = null;
            foreach (var pt in _points)
            {
                var isPeak = ReferenceEquals(pt.Episode, peakEp);
                if (isPeak) peakPt = pt;

                var dotColor = Color.FromArgb(AnimeEpisode.GetScoreTierHex(pt.Episode.Score));
                var radius = isPeak ? 4.5f : (pt.Episode.IsTopEpisode ? 3.8f : 2.2f);

                canvas.FillColor = dotColor;
                canvas.FillCircle(pt.X, pt.Y, radius);

                if (isPeak || pt.Episode.IsTopEpisode)
                {
                    canvas.StrokeColor = Color.FromArgb("#CCFBBF24");
                    canvas.StrokeSize = isPeak ? 1.5f : 1f;
                    canvas.DrawCircle(pt.X, pt.Y, radius + 1.5f);
                }
            }

            if (peakPt.HasValue)
            {
                var p = peakPt.Value;
                var label = $"Ep {p.Episode.EpisodeId} ({p.Episode.Score!.Value.ToString("0.00", CultureInfo.InvariantCulture)})";
                var labelX = Math.Clamp(p.X - 38f, leftPad, leftPad + plotW - 76f);
                var labelY = p.Y > topPad + 18f ? p.Y - 18f : p.Y + 7f;
                canvas.FontSize = 9.5f;
                canvas.FontColor = Color.FromArgb("#FDE68A");
                canvas.DrawString(label, labelX, labelY, 76f, 13f,
                    HorizontalAlignment.Center, VerticalAlignment.Center);
            }

            // X-axis first & last episode labels
            canvas.FontSize = 9.5f;
            canvas.FontColor = Color.FromArgb("#80FFFFFF");
            var bottomY = topPad + plotH + 3f;
            canvas.DrawString($"Ep {minEp}", leftPad, bottomY, 60f, 14f,
                HorizontalAlignment.Left, VerticalAlignment.Top);
            canvas.DrawString($"Ep {maxEp}", leftPad + plotW - 60f, bottomY, 60f, 14f,
                HorizontalAlignment.Right, VerticalAlignment.Top);
        }
    }
}
