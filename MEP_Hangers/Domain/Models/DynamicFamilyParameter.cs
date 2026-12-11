using System.ComponentModel;
using System.Runtime.CompilerServices;
using Autodesk.Revit.DB;

namespace MEP_Hangers.Domain.Models
{
    public class DynamicFamilyParameter : INotifyPropertyChanged
    {
        public string Name { get; set; } = string.Empty;
        public string GroupName { get; set; } = "Dimensions";
        public StorageType StorageType { get; set; } = StorageType.Double;
        public string UnitLabel { get; set; } = "mm";
        public bool IsReadOnly { get; set; }
        public bool IsInstanceParameter { get; set; }

        private double _internalDoubleValue;
        public double InternalDoubleValue
        {
            get => _internalDoubleValue;
            set
            {
                if (Math.Abs(_internalDoubleValue - value) > 1e-6)
                {
                    _internalDoubleValue = value;
                    OnPropertyChanged();
                }
            }
        }

        private double _displayDoubleValue;
        public double DisplayDoubleValue
        {
            get => _displayDoubleValue;
            set
            {
                if (Math.Abs(_displayDoubleValue - value) > 1e-4)
                {
                    _displayDoubleValue = value;
                    _internalDoubleValue = value / 304.8; // Convert mm to feet for length
                    IsModifiedByUser = true;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(InternalDoubleValue));
                }
            }
        }

        private string _stringValue = string.Empty;
        public string StringValue
        {
            get => _stringValue;
            set
            {
                if (_stringValue != value)
                {
                    _stringValue = value;
                    IsModifiedByUser = true;
                    OnPropertyChanged();
                }
            }
        }

        private int _intValue;
        public int IntValue
        {
            get => _intValue;
            set
            {
                if (_intValue != value)
                {
                    _intValue = value;
                    IsModifiedByUser = true;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsModifiedByUser { get; set; }
        public bool IsFirstInGroup { get; set; }

        public bool IsDoubleType => StorageType == StorageType.Double;
        public bool IsStringType => StorageType == StorageType.String || StorageType == StorageType.ElementId;
        public bool IsIntegerType => StorageType == StorageType.Integer;
        public bool IsEditable => !IsReadOnly;
        public string ScopeLabel => IsInstanceParameter ? "Instance" : "Type";

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
