using System;
using Microsoft.Extensions.DependencyInjection;

namespace MALPlus.XShared.Utils
{
    /// <summary>
    ///     The one place the app's services are registered and resolved.
    /// </summary>
    /// <remarks>
    ///     This replaces MvvmLight's <c>SimpleIoc.Default</c>, which was a static service locator baked
    ///     into an archived toolkit. The registrations are the same, but they now go through
    ///     <see cref="IServiceCollection"/> and are resolved from a built <see cref="IServiceProvider"/>.
    ///     <para>
    ///     The static surface is deliberate: the shared view models and the platform adapters resolve
    ///     services from a static context (a view model's property getter, a background task) where no
    ///     constructor is available. Everything is registered before <see cref="Build"/> is called, from
    ///     <c>MauiViewModelLocator.RegisterDependencies</c>, and the container is then read-only.
    ///     </para>
    /// </remarks>
    public static class AppServices
    {
        /// <summary>
        ///     The registration surface. Add to it before <see cref="Build"/>.
        /// </summary>
        public static IServiceCollection Services { get; } = new ServiceCollection();

        private static IServiceProvider _provider;

        public static bool IsBuilt => _provider != null;

        /// <summary>
        ///     The built provider. Throws when used before <see cref="Build"/>.
        /// </summary>
        public static IServiceProvider Provider
            => _provider ?? throw new InvalidOperationException(
                "MAL+ services have not been built yet. RegisterDependencies must run first.");

        /// <summary>
        ///     Freezes the registrations into a provider. Calling it twice is a no-op.
        /// </summary>
        public static void Build()
        {
            if (_provider != null)
                return;

            _provider = Services.BuildServiceProvider();
        }

        /// <summary>
        ///     Resolves a required service, throwing when it was never registered.
        /// </summary>
        public static T Get<T>() where T : class
        {
            var service = Provider.GetService<T>();
            return service ?? throw new InvalidOperationException(
                "MAL+ has no service registered for " + typeof(T).Name + ".");
        }

        /// <summary>
        ///     Resolves the keyed service registered under <paramref name="key"/>.
        /// </summary>
        /// <remarks>
        ///     Keyed registration is what replaced <c>GetInstance&lt;T&gt;("manga")</c>: the same view
        ///     model type is offered twice, once as the anime list and once as the manga list.
        /// </remarks>
        public static T Get<T>(string key) where T : class
        {
            var service = Provider.GetKeyedService<T>(key);
            return service ?? throw new InvalidOperationException(
                "MAL+ has no service registered for " + typeof(T).Name + " with key '" + key + "'.");
        }

        /// <summary>
        ///     Resolves an optional service, returning false instead of throwing.
        /// </summary>
        public static bool TryGet<T>(out T service) where T : class
        {
            service = Provider.GetService<T>();
            return service != null;
        }
    }
}