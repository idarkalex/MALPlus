using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using MALPlus.Controls;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.AnimeScrapped;
using MALPlus.Models.Models.Favourites;
using MALPlus.Models.Interfaces;
using MALPlus.XShared.NavArgs;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;
using MALPlus.XShared.ViewModels.Details;
using MALPlus.Services;

namespace MALPlus.Views;

public partial class AnimeDetailsPage
{
    public sealed class AnimeCharacterCard
    {
        public AnimeCharacterCard(AnimeDetailsPageViewModel.AnimeStaffDataViewModels.AnimeCharacterStaffModelViewModel pair)
        {
            AnimeCharacter = pair?.AnimeCharacter;
            AnimeStaffPerson = pair?.AnimeStaffPerson;
            var character = AnimeCharacter?.Data as MALPlus.Models.Models.Favourites.AnimeCharacter;
            Role = character?.Role ?? string.Empty;
            Favorites = character?.Favorites ?? 0;
            // Only the Japanese seiyuu. Tenrai hands over up to 32 voice actors per character
            // across ten languages, and the card has room for exactly one row.
            JapaneseVoice =
                (pair?.VoiceActors ?? new List<FavouriteViewModel>())
                .FirstOrDefault(actor => actor?.Data is MALPlus.Models.Models.Favourites.AnimeStaffPerson va &&
                                        string.Equals(va.Language, "Japanese", StringComparison.OrdinalIgnoreCase))
                ?? (pair?.VoiceActors ?? new List<FavouriteViewModel>()).FirstOrDefault(actor => actor?.Data != null);
            VoiceFavorites = (JapaneseVoice?.Data as MALPlus.Models.Models.Favourites.AnimeStaffPerson)?.Favorites ?? 0;
        }

        public FavouriteViewModel AnimeCharacter { get; }
        public FavouriteViewModel AnimeStaffPerson { get; }

        /// <summary>The Japanese voice actor, or null when the character has none.</summary>
        public FavouriteViewModel JapaneseVoice { get; }

        public bool HasJapaneseVoice => JapaneseVoice?.Data != null && !string.IsNullOrEmpty(JapaneseVoice.Data.Name);

        public string Role { get; }

        public bool HasRole => !string.IsNullOrEmpty(Role);

        public int Favorites { get; }

        public string FavoritesText => Favorites > 0 ? ShortNumber(Favorites) : string.Empty;

        public bool HasFavorites => Favorites > 0;

        public int VoiceFavorites { get; }

        public string VoiceFavoritesText => VoiceFavorites > 0 ? ShortNumber(VoiceFavorites) : string.Empty;

        public bool HasVoiceFavorites => VoiceFavorites > 0;

        internal static string ShortNumber(int value) =>
            value >= 1000 ? (value / 1000d).ToString("0.#") + "K" : value.ToString();
    }

    /// <summary>
    /// Staff and manga rows bind straight to FavouriteViewModel.Data, which is typed as the
    /// FavouriteBase and therefore has no Role/Favorites/PrimaryPosition. These wrappers
    /// unwrap the concrete type so the templates can bind real fields.
    /// </summary>
    public sealed class StaffCard
    {
        public StaffCard(FavouriteViewModel person)
        {
            Person = person;
            var staff = person?.Data as MALPlus.Models.Models.Favourites.AnimeStaffPerson;
            PrimaryPosition = staff?.PrimaryPosition ?? string.Empty;
            ExtraPositions = staff?.ExtraPositions ?? 0;
            // Up to two lines of roles, the rest folded into a count so a six role person
            // does not push the row past its height. "+2" on its own said nothing; this says
            // what the roles are.
            var roles = staff?.Positions;
            if (roles != null && roles.Count > 0)
            {
                RoleLineOne = roles[0];
                if (roles.Count > 1)
                    RoleLineTwo = roles.Count > 2
                        ? $"{roles[1]}  +{roles.Count - 2} more"
                        : roles[1];
            }
        }

        public FavouriteViewModel Person { get; }
        public string Name => Person?.Data?.Name ?? string.Empty;
        public string ImgUrl => Person?.Data?.ImgUrl ?? string.Empty;
        public string Id => Person?.Data?.Id ?? string.Empty;
        public string PrimaryPosition { get; }
        public bool HasPrimaryPosition => !string.IsNullOrEmpty(PrimaryPosition);
        public int ExtraPositions { get; }
        public bool HasExtraPositions => ExtraPositions > 0;
        public string RoleLineOne { get; }
        public string RoleLineTwo { get; }
        public bool HasRoleLineOne => !string.IsNullOrEmpty(RoleLineOne);
        public bool HasRoleLineTwo => !string.IsNullOrEmpty(RoleLineTwo);
    }

    public sealed class MangaCharacterCard
    {
        public MangaCharacterCard(FavouriteViewModel character)
        {
            Character = character;
            var data = character?.Data as MALPlus.Models.Models.Favourites.AnimeCharacter;
            Role = data?.Role ?? string.Empty;
            Favorites = data?.Favorites ?? 0;
        }

        public FavouriteViewModel Character { get; }
        public string Name => Character?.Data?.Name ?? string.Empty;
        public string ImgUrl => Character?.Data?.ImgUrl ?? string.Empty;
        public string Id => Character?.Data?.Id ?? string.Empty;
        public string Role { get; }
        public bool HasRole => !string.IsNullOrEmpty(Role);
        public int Favorites { get; }
        public string FavoritesText => Favorites > 0 ? AnimeCharacterCard.ShortNumber(Favorites) : string.Empty;
        public bool HasFavorites => Favorites > 0;
    }
}
