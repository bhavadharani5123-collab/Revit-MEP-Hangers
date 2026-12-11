using Autodesk.Revit.UI;

namespace MEP_Hangers.Application.ExternalEvents
{
    public interface IRevitExternalEventBroker
    {
        void QueueAction(Action<UIApplication> action, string actionName = "RevitAction");
    }

    public class RevitExternalEventBroker : IExternalEventHandler, IRevitExternalEventBroker
    {
        private readonly ExternalEvent _externalEvent;
        private readonly Queue<(Action<UIApplication> Action, string Name)> _actionQueue = new();
        private readonly object _lock = new();

        public RevitExternalEventBroker()
        {
            _externalEvent = ExternalEvent.Create(this);
        }

        public void QueueAction(Action<UIApplication> action, string actionName = "RevitAction")
        {
            lock (_lock)
            {
                _actionQueue.Enqueue((action, actionName));
            }
            _externalEvent.Raise();
        }

        public void Execute(UIApplication app)
        {
            (Action<UIApplication> Action, string Name)? task = null;
            lock (_lock)
            {
                if (_actionQueue.Count > 0)
                {
                    task = _actionQueue.Dequeue();
                }
            }

            if (task.HasValue)
            {
                try
                {
                    task.Value.Action.Invoke(app);
                }
                catch (Exception ex)
                {
                    TaskDialog.Show("MEP Hangers Error", $"Error executing '{task.Value.Name}':\n{ex.Message}");
                }
            }
        }

        public string GetName() => "MEP Hangers External Event Broker";
    }
}
