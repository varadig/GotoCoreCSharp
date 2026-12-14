using GotoCore.Model;
using NUnit.Framework;

namespace GotoCore.Tests
{
    public class ObservablePropertyNotifyTests
    {
        [Test]
        public void ListenerSettingValue_LaterListenersReceiveLatestValue()
        {
            var property = new ObservableProperty<int>(0);
            var lastSeenBySecond = -1;
            property.Subscribe(v => { if (v == 1) property.Value = 2; }, invokeImmediately: false);
            property.Subscribe(v => lastSeenBySecond = v, invokeImmediately: false);

            property.Value = 1;

            Assert.AreEqual(2, lastSeenBySecond);
        }

        [Test]
        public void SetAndNotify_DuringNotify_LaterListenersReceiveLatestValue()
        {
            var property = new ObservableProperty<int>(0);
            var lastSeenBySecond = -1;
            property.Subscribe(v => { if (v == 1) property.SetAndNotify(2); }, invokeImmediately: false);
            property.Subscribe(v => lastSeenBySecond = v, invokeImmediately: false);

            property.SetAndNotify(1);

            Assert.AreEqual(2, lastSeenBySecond);
        }
    }
}
