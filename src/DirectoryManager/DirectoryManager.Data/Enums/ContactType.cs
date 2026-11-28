using System.ComponentModel;

namespace DirectoryManager.Data.Enums
{
    /// <summary>
    /// A way to reach a listed business. Stored as its number, so new kinds are added at the end
    /// (or before Other) with a new number and existing numbers never change.
    /// </summary>
    public enum ContactType
    {
        Unknown = 0,

        Email = 1,

        Telegram = 2,

        [Description("SimpleX")]
        SimpleX = 3,

        Signal = 4,

        Session = 5,

        Matrix = 6,

        [Description("XMPP")]
        Xmpp = 7,

        Discord = 8,

        X = 9,

        Nostr = 10,

        [Description("WhatsApp")]
        WhatsApp = 11,

        Phone = 12,

        [Description("Support page")]
        SupportPage = 13,

        Other = 99,
    }
}
