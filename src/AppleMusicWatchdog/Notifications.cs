using System;
using System.Security;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace AppleMusicWatchdog;

static class Notifications {
    // A silent Windows notification, so it doesn't talk over the music. Windows won't show
    // it before the window has been opened once to add the Start menu shortcut.
    public static void Show(string title, string text) {
        try {
            var xml = new XmlDocument();
            xml.LoadXml($"<toast><visual><binding template=\"ToastGeneric\"><text>{SecurityElement.Escape(title)}</text><text>{SecurityElement.Escape(text)}</text></binding></visual><audio silent=\"true\"/></toast>");
            ToastNotificationManager.CreateToastNotifier(Program.AppId).Show(new ToastNotification(xml));
        }
        catch (Exception) { }
    }
}
