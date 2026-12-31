using System.Diagnostics.CodeAnalysis;
using Teddy.Mobile.Storage;
using Teddy.Ui.Capture;

namespace Teddy.Mobile.Capture;

/// <summary>
/// Where the phone keeps the notifications it captured (D7, #111): one durable file in the app's private folder, which
/// no other app can read and Android's backups and device transfers leave out (<see cref="DurableTextFile"/>).
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Android's file system: tried on the phone (docs/development.md); what is kept and for how long is CapturedNotifications', tested in Teddy.Ui.Tests.")]
internal sealed class FileCaptureStore() : DurableTextFile("captured", "The captured notifications' file couldn't be kept."), ICaptureStore;
