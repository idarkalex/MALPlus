using System.Threading.Tasks;

namespace MALPlus.Adapters
{
    public interface IPinTileService
    {
        bool IsSupported { get; }
        Task<bool> PinAnimeAsync(int malId, string title, string imageUrl, bool isManga = false);
    }
}
