using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using MALPlus.Adapters;
using MALPlus.XShared.Interfaces;

namespace MALPlus.XShared.BL
{

    public class EnglishTitlesProvider : IEnglishTitlesProvider
    {
        private const string StorageFile = "english_titles_cache.json";

        private bool _hasSomethingChanged;

        // The library fetch and the details prefetch batches run concurrently and both feed this
        // dictionary; unsynchronised writes corrupt its buckets and every later access throws.
        private readonly object _gate = new();
        private readonly IDataCache _cache;
        private Dictionary<string, string> _englishTitles;

        public EnglishTitlesProvider(IDataCache cache)
        {
            _cache = cache;
        }

        public Task Init()
        {
            return LoadData();
        }

        public void AddOrUpdate(int id, bool isAnime, string title)
        {
            if(string.IsNullOrEmpty(title))
                return;

            var sId = FormatId(id, isAnime);

            lock (_gate)
            {
                if (_englishTitles == null)
                    return;
                if (!_englishTitles.ContainsKey(sId) || _englishTitles[sId] != title)
                {
                    _englishTitles[sId] = title;
                    _hasSomethingChanged = true;
                }
            }
        }

        private string FormatId(int id, bool isAnime)
        {
            return $"{(isAnime ? "a" : "m")}{id}";
        }

        public bool TryGetEnglishTitleForSeries(int id, bool isAnime, out string title)
        {
            var sId = FormatId(id, isAnime);

            lock (_gate)
            {
                if (_englishTitles != null && _englishTitles.TryGetValue(sId, out title))
                    return true;
            }

            title = null;
            return false;
        }

        public async Task SaveData()
        {
            Dictionary<string, string> snapshot;
            lock (_gate)
            {
                if (!_hasSomethingChanged || _englishTitles == null)
                    return;
                snapshot = new Dictionary<string, string>(_englishTitles);
                _hasSomethingChanged = false;
            }
            try
            {
                await _cache.SaveData(snapshot, StorageFile, null).ConfigureAwait(false);
            }
            catch
            {
                lock (_gate)
                {
                    _hasSomethingChanged = true;
                }
                throw;
            }
        }

        private async Task LoadData()
        {
            var loaded = await _cache.RetrieveData<Dictionary<string, string>>(
                StorageFile,
                null,
                0) ?? new Dictionary<string, string>();
            lock (_gate)
            {
                _englishTitles = loaded;
            }
        }
    }
}
