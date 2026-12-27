using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using MALPlus.Adapters;
using MALPlus.Models.Interfaces;
using MALPlus.Models.Models;
using MALPlus.Models.Models.Forums;
using MALPlus.Models.Models.Notifications;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.ViewModels;
using IHandyDataStorage = MALPlus.XShared.ViewModels.Interfaces.IHandyDataStorage;

namespace MALPlus.XShared.BL
{
    public class HandyDataStorage : IHandyDataStorage
    {
        private readonly IDataCache _dataCache;

        public HandyDataStorage(IApplicationDataService applicationDataService, IDataCache dataCache)
        {
            _dataCache = dataCache;
        }

        public async void Init()
        {
            try
            {
                var loaded =
                    await _dataCache.RetrieveDataRoaming<Dictionary<string, List<StarredForumMessage>>>("starred_messages", 0);
                lock (_sync)
                    _starredMessages = loaded ?? new Dictionary<string, List<StarredForumMessage>>();
            }
            catch
            {
                lock (_sync)
                    _starredMessages ??= new Dictionary<string, List<StarredForumMessage>>();
            }
        }

        public async Task SaveData()
        {
            Dictionary<string, List<StarredForumMessage>> snapshot = null;
            lock (_sync)
            {
                if (!_updated)
                    return;
                _updated = false;
                snapshot = _starredMessages.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
            }
            try
            {
                await _dataCache.SaveDataRoaming(snapshot, "starred_messages");
            }
            catch
            {
                lock (_sync)
                    _updated = true;
                throw;
            }
        }

        #region ModulesAccessors

        public IHandyDataStorageModule<MalUser> PinnedUsers { get; } =
            new HandyDataStorageModule<MalUser>("PinnedUsers", true);

        public IHandyDataStorageModule<WatchedTopicModel> WatchedTopics { get; } =
            new HandyDataStorageModule<WatchedTopicModel>("WatchedTopics", true);

        public IHandyDataStorageModule<AiringShowNotificationEntry> RegisteredAiringNotifications { get; } =
            new HandyDataStorageModule<AiringShowNotificationEntry>("AiringNotifications",true);

        #endregion


        #region StarredMessages

        private readonly object _sync = new object();
        private bool _updated;
        private Dictionary<string, List<StarredForumMessage>> _starredMessages = new Dictionary<string, List<StarredForumMessage>>();


        public void ResetStarredMessages(MalUser user)
        {
            if (user?.Name == null)
                return;
            var key = user.Name.ToLowerInvariant();
            lock (_sync)
            {
                if (_starredMessages.Remove(key))
                    _updated = true;
            }
        }

        public void ResetStarredMessages()
        {
            lock (_sync)
            {
                _starredMessages = new Dictionary<string, List<StarredForumMessage>>();
                _updated = true;
            }
        }

        public void StarForumMessage(StarredForumMessage forumMessage)
        {
            if (forumMessage?.Poster?.Name == null)
                return;
            var key = forumMessage.Poster.Name.ToLowerInvariant();
            lock (_sync)
            {
                if (!_starredMessages.TryGetValue(key, out var list))
                {
                    _starredMessages.Add(key, new List<StarredForumMessage> { forumMessage });
                    _updated = true;
                }
                else if (list.All(message => message.MessageId != forumMessage.MessageId))
                {
                    list.Add(forumMessage);
                    list[0].Poster = forumMessage.Poster; //update first poster entry
                    _updated = true;
                }
            }
        }

        public void UnstarForumMessage(string messageId, MalUser poster)
        {
            if (poster?.Name == null)
                return;
            var key = poster.Name.ToLowerInvariant();
            lock (_sync)
            {
                if (_starredMessages.TryGetValue(key, out var list))
                {
                    var idx = list.FindIndex(message => message.MessageId == messageId);
                    if (idx >= 0)
                    {
                        list.RemoveAt(idx);
                        if (list.Count == 0)
                            _starredMessages.Remove(key);
                        _updated = true;
                    }
                }
            }
        }

        public bool IsMessageStarred(string forumMessageId, MalUser poster)
        {
            if (poster?.Name == null)
                return false;
            var key = poster.Name.ToLowerInvariant();
            lock (_sync)
            {
                return _starredMessages.TryGetValue(key, out var list) &&
                       list.Any(message => message.MessageId == forumMessageId);
            }
        }

        public ReadOnlyDictionary<string, List<StarredForumMessage>> StarredMessages
        {
            get
            {
                lock (_sync)
                    return new ReadOnlyDictionary<string, List<StarredForumMessage>>(
                        _starredMessages.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));
            }
        }


        #endregion
    }
}
