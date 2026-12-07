using System;

namespace MALPlus.XShared.Utils
{
    /// <summary>
    ///     Logging surface for MALPlus.Core, which cannot reference the app project's
    ///     <c>AppLog</c>. The app registers its file logger as the sink at startup
    ///     (<c>App</c> constructor); until then — or if registration never happens, as in
    ///     unit tests — entries fall back to <see cref="Console.WriteLine(string)">, which
    ///     reaches logcat on Android and the console on Windows.
    /// </summary>
    public static class CoreLog
    {
        /// <summary>Optional (source, message) sink, typically the app's file logger.</summary>
        public static Action<string, string> WarnSink;

        public static void Warn(string source, string message)
        {
            var sink = WarnSink;
            if (sink != null)
            {
                try
                {
                    sink(source, message);
                    return;
                }
                catch
                {
                    // fall through to console
                }
            }
            Console.WriteLine($"[{source}] {message}");
        }
    }
}
