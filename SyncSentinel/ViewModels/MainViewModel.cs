using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SyncSentinel.Models;
using SyncSentinel.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace SyncSentinel.ViewModels
{
    public partial class MainViewModel : ObservableObject
    {
        public ObservableCollection<SyncItem> ActiveSyncs { get; } = new();

        [ObservableProperty]
        private string _sourceDirectory = @"C:\temp\Source";

        [ObservableProperty]
        private string _destinationDirectory = @"C:\temp\Destination";

        [ObservableProperty]
        private bool _isEngineRunning;

        private SyncEngine _engine;

        private bool _isDarkMode = true;

        [ObservableProperty]
        private string _themeIcon = "☀";

        [RelayCommand]
        private void StartEngine()
        {
            Directory.CreateDirectory(SourceDirectory);
            Directory.CreateDirectory(DestinationDirectory);

            _engine = new SyncEngine(SourceDirectory, DestinationDirectory, OnProgressUpdate);
            _engine.Start();

            IsEngineRunning = true;
        }

        [RelayCommand]
        private void StopEngine()
        {
            _engine?.Stop();
            IsEngineRunning = false;
        }

        [RelayCommand]
        private void ClearCompleted()
        {
            var completedItems = ActiveSyncs.Where(x => x.ProgressPercentage >= 100).ToList();

            foreach (var item in completedItems)
            {
                ActiveSyncs.Remove(item);
            }
        }

        [RelayCommand]
        private void ToggleTheme()
        {
            _isDarkMode = !_isDarkMode;

            ThemeIcon = _isDarkMode ? "☀" : "🌙";

            string themePath = _isDarkMode ? "Themes/DarkTheme.xaml" : "Themes/LightTheme.xaml";
            var newTheme = new ResourceDictionary { Source = new Uri(themePath, UriKind.Relative) };

            Application.Current.Resources.MergedDictionaries.Clear();
            Application.Current.Resources.MergedDictionaries.Add(newTheme);
        }

        private void OnProgressUpdate(string fileName, string status, double progress)
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                var existingItem = ActiveSyncs.FirstOrDefault(x => x.FileName == fileName);

                if (existingItem != null)
                {
                    existingItem.Status = status;
                    existingItem.ProgressPercentage = progress;
                }
                else
                {
                    ActiveSyncs.Add(new SyncItem
                    {
                        FileName = fileName,
                        Status = status,
                        ProgressPercentage = progress
                    });
                }
            });
        }

    }
}
