using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using MALPlus.XShared.Interfaces;
using MALPlus.XShared.Utils;
using MALPlus.XShared.ViewModels;

namespace MALPlus.XShared.BL
{
    public class HandyDataStorageModule<T> : IHandyDataStorageModule<T>
    {
        private readonly string _key;
        private readonly bool _atomicObjects;
        public ObservableCollection<T> StoredItems { get; private set; }
        public bool Batch { get; set; }

        public HandyDataStorageModule(string key,bool atomicObjects)
        {
            _key = key;
            _atomicObjects = atomicObjects;
            StoredItems = new ObservableCollection<T>();
            LoadData();
        }

        private void StoredItemsOnCollectionChanged(object sender, NotifyCollectionChangedEventArgs notifyCollectionChangedEventArgs)
        {
            if (!_atomicObjects)
            {
                if (notifyCollectionChangedEventArgs.NewItems != null)
                {
                    foreach (var obj in notifyCollectionChangedEventArgs.NewItems)
                    {
                        if (obj is INotifyPropertyChanged newItem)
                            newItem.PropertyChanged += NotifyOnPropertyChanged;
                    }
                }
                if (notifyCollectionChangedEventArgs.OldItems != null)
                {
                    foreach (var obj in notifyCollectionChangedEventArgs.OldItems)
                    {
                        if (obj is INotifyPropertyChanged oldItem)
                            oldItem.PropertyChanged -= NotifyOnPropertyChanged;
                    }
                }
            }
            if(!Batch)
                SaveData();
        }

        public void LoadData()
        {
            if (StoredItems != null)
                StoredItems.CollectionChanged -= StoredItemsOnCollectionChanged;

            var data = ResourceLocator.ApplicationDataService[_key] as string;
            if (data != null)
                StoredItems = new ObservableCollection<T>(JsonSerializer.Deserialize<List<T>>(data, AppJson.Options) ?? new List<T>());
            else
                StoredItems = new ObservableCollection<T>();

            StoredItems.CollectionChanged += StoredItemsOnCollectionChanged;

            if(_atomicObjects)
                return;
            StoredItems.ForEach(obj =>
            {
                var notify = (obj as INotifyPropertyChanged);
                notify.PropertyChanged += NotifyOnPropertyChanged;
            });
        }

        public void StartBatch()
        {
            Batch = true;
        }

        public void CommitBatch()
        {
            Batch = false;
            SaveData();
        }

        private void NotifyOnPropertyChanged(object sender, PropertyChangedEventArgs propertyChangedEventArgs)
        {
            SaveData();
        }

        public void SaveData()
        {
            ResourceLocator.ApplicationDataService[_key] = JsonSerializer.Serialize(StoredItems, AppJson.Options);
        }

        public void SetCollection(IEnumerable<T> items)
        {
            StoredItems = new ObservableCollection<T>(items);
            StoredItems.CollectionChanged += StoredItemsOnCollectionChanged;

            if (_atomicObjects)
                return;
            StoredItems.ForEach(obj =>
            {
                var notify = (obj as INotifyPropertyChanged);
                notify.PropertyChanged += NotifyOnPropertyChanged;
            });
        }
    }
}
