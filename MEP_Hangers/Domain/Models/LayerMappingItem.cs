using Autodesk.Revit.DB;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MEP_Hangers.Domain.Models
{
    public class LayerMappingItem : INotifyPropertyChanged
    {
        private int _layerNumber;
        private string _layerName = string.Empty;
        private string _layerDescription = string.Empty;
        private ElementId _mepElementId = ElementId.InvalidElementId;
        private string _mepCategory = "Cable Tray";
        private double _elevationMm;
        private string _status = "Pending";
        private bool _isAssigned;

        public int LayerNumber
        {
            get => _layerNumber;
            set { _layerNumber = value; OnPropertyChanged(); }
        }

        public string LayerName
        {
            get => _layerName;
            set { _layerName = value; OnPropertyChanged(); }
        }

        public string LayerDescription
        {
            get => _layerDescription;
            set { _layerDescription = value; OnPropertyChanged(); }
        }

        public ElementId MepElementId
        {
            get => _mepElementId;
            set 
            { 
                _mepElementId = value; 
                OnPropertyChanged(); 
                OnPropertyChanged(nameof(ElementIdDisplay));
                IsAssigned = value != null && value != ElementId.InvalidElementId;
            }
        }

        public string ElementIdDisplay => (MepElementId != null && MepElementId != ElementId.InvalidElementId) ? MepElementId.GetIdValue().ToString() : "—";

        public string MepCategory
        {
            get => _mepCategory;
            set { _mepCategory = value; OnPropertyChanged(); }
        }

        public double ElevationMm
        {
            get => _elevationMm;
            set { _elevationMm = value; OnPropertyChanged(); }
        }

        public string Status
        {
            get => _status;
            set { _status = value; OnPropertyChanged(); }
        }

        public bool IsAssigned
        {
            get => _isAssigned;
            set { _isAssigned = value; OnPropertyChanged(); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
