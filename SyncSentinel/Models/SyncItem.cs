using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SyncSentinel.Models
{
    public partial class SyncItem : ObservableObject
    {
        public string FileName { get; set; }
        public string FilePath { get; set; }

        [ObservableProperty]
        private string _status; //"Pending", "Syncing...", "Completed", "Retrying..."

        [ObservableProperty]
        private double _progressPercentage;
    }
}
