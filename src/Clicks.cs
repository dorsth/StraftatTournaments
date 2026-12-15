// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

namespace StraftatTournaments
{
    /// <summary>
    /// The left and right mouse button in a match log: every press and release, timed to a tenth of a millisecond
    /// from the input system's own event times (not frames), while you're alive. And from them, what a person's
    /// hands don't do: an auto clicker (clicks too fast, or spaced too evenly), and a left click then a right click
    /// repeated with the same gap every time, which is how a cancel macro looks. People are off by 10 ms
    /// or more each time; a macro is within a millisecond or two.
    /// </summary>
    internal static class Clicks
    {
        private const int MaxRows = 40000;
        private static bool _on;
        private static double _t0;
        private static readonly bool[] _btn = new bool[2];
        private static readonly StringBuilder _rows = new StringBuilder(1 << 14);
        private static int _count;
        private static readonly List<double>[] _down = { new List<double>(), new List<double>() };
        private static readonly List<double> _holds = new List<double>();
        private static double _leftDownAt = -1;
        // A worn mouse switch bounces: one press reads as press, release, press within a few ms. A press this soon
        // after a release of the same button is the same click (counted as a bounce, not as a click).
        private const double Bounce = 15.0;
        private static readonly double[] _upAt = { -1e9, -1e9 };
        private static readonly double[] _lastDown = new double[2];
        private static int _bounces;
        private static bool _hooked;

        internal static Func<bool> Alive = () => false;

        internal static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            InputSystem.onEvent += OnEvent;
        }

        internal static void Begin()
        {
            _on = true;
            _t0 = InputState.currentTime;
            _btn[0] = _btn[1] = false;
            _rows.Length = 0;
            _count = 0;
            _down[0].Clear();
            _down[1].Clear();
            _holds.Clear();
            _leftDownAt = -1;
            _upAt[0] = _upAt[1] = -1e9;
            _lastDown[0] = _lastDown[1] = 0;
            _bounces = 0;
        }

        internal static void Stop() { _on = false; }

        private static void OnEvent(InputEventPtr e, InputDevice d)
        {
            try
            {
                if (!_on || !(d is Mouse m)) return;
                if (!e.IsA<StateEvent>() && !e.IsA<DeltaStateEvent>()) return;
                Check(m.leftButton, 0, e);
                Check(m.rightButton, 1, e);
            }
            catch (System.Exception ex) { TournamentPlugin.WarnOnce("Clicks.OnEvent", ex); }
        }

        private static void Check(ButtonControl b, int i, InputEventPtr e)
        {
            if (!b.ReadValueFromEvent(e, out float v)) return;
            bool down = v > 0.5f;
            if (down == _btn[i]) return;
            _btn[i] = down;
            if (!Alive()) return;
            double ms = (e.time - _t0) * 1000.0;
            // the rows keep every change as it came; the numbers below leave the bounces out
            if (down && ms - _upAt[i] < Bounce)
            {
                // the same click: its release didn't happen, it's held until the next one
                _bounces++;
                if (i == 0 && _holds.Count > 0) { _holds.RemoveAt(_holds.Count - 1); _leftDownAt = _lastDown[0]; }
            }
            else
            {
                if (down) { _down[i].Add(ms); _lastDown[i] = ms; }
                else _upAt[i] = ms;
                if (i == 0)
                {
                    if (down) _leftDownAt = ms;
                    else if (_leftDownAt >= 0) { _holds.Add(ms - _leftDownAt); _leftDownAt = -1; }
                }
            }
            if (_count >= MaxRows) return;
            if (_count > 0) _rows.Append(",\n");
            _rows.Append("    [").Append(Math.Round(ms, 1).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(i).Append(',').Append(down ? 1 : 0).Append(']');
            _count++;
        }

        /// <summary>The rows for the log: when (ms into the match, to a tenth), which button, down or up.</summary>
        internal static void Append(StringBuilder sb)
        {
            sb.Append("  \"clicks\": {\n");
            sb.Append("    \"buttons\": \"0 is left, 1 is right\",\n");
            sb.Append("    \"columns\": [\"ms\", \"button\", \"down\"],\n");
            sb.Append("    \"rows\": [\n").Append(_rows).Append("\n    ]\n  }");
        }

        internal static JObject Summary()
        {
            var left = _down[0];
            var right = _down[1];
            // the most clicks in any one second
            int maxCps = 0;
            for (int a = 0, b = 0; b < left.Count; b++)
            {
                while (left[b] - left[a] > 1000) a++;
                maxCps = Math.Max(maxCps, b - a + 1);
            }
            // the most even run of fast clicks: 10 or more in a row, each under 250 ms after the one before
            double bestCv = -1, bestMean = 0;
            int bestRun = 0;
            int start = 0;
            for (int i = 1; i <= left.Count; i++)
            {
                if (i < left.Count && left[i] - left[i - 1] < 250) continue;
                int n = i - start;
                if (n >= 10)
                {
                    var gaps = Enumerable.Range(start + 1, n - 1).Select(k => left[k] - left[k - 1]).ToList();
                    double mean = gaps.Average(), cv = mean > 0 ? Std(gaps) / mean : 0;
                    if (bestCv < 0 || cv < bestCv) { bestCv = cv; bestMean = mean; bestRun = n; }
                }
                start = i;
            }
            var shortHolds = _holds.Where(h => h < 80).ToList();
            double holdMean = shortHolds.Count > 0 ? shortHolds.Average() : 0;
            return new JObject
            {
                ["left"] = left.Count,
                ["right"] = right.Count,
                ["maxClicksPerSecond"] = maxCps,
                ["evenestRun"] = bestRun == 0 ? null : new JObject { ["clicks"] = bestRun, ["meanGapMs"] = Math.Round(bestMean, 2), ["spread"] = Math.Round(bestCv, 4) },
                ["shortHolds"] = shortHolds.Count,
                ["shortHoldStdMs"] = shortHolds.Count >= 10 ? Math.Round(Std(shortHolds), 2) : (double?)null,
                ["shortHoldMeanMs"] = shortHolds.Count >= 10 ? Math.Round(holdMean, 2) : (double?)null,
                // presses read twice by a bouncing switch (left out of everything here)
                ["bounces"] = _bounces,
                // a cancel: a left click, then a right click
                ["leftThenRight"] = Pairs(left, right),
            };
        }

        // every press of one button followed by a press of the other within 150 ms: how many, and how even the gap is.
        // Both pressed at once (under 8 ms apart, often in the same input event) isn't a cancel and is counted apart.
        private static JObject Pairs(List<double> first, List<double> then)
        {
            var gaps = new List<double>();
            int together = 0;
            int j = 0;
            foreach (double t in first)
            {
                while (j < then.Count && then[j] < t) j++;
                if (j >= then.Count || then[j] - t > 150) continue;
                if (then[j] - t < 8) together++;
                else gaps.Add(then[j] - t);
            }
            if (gaps.Count == 0) return new JObject { ["count"] = 0, ["together"] = together };
            return new JObject { ["count"] = gaps.Count, ["meanGapMs"] = Math.Round(gaps.Average(), 2), ["stdMs"] = gaps.Count >= 2 ? Math.Round(Std(gaps), 2) : 0, ["together"] = together };
        }

        private static double Std(List<double> v)
        {
            if (v.Count < 2) return 0;
            double m = v.Average();
            return Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / (v.Count - 1));
        }
    }
}
