using System.Net;

namespace BudgetManager.Ui.Outbox;

/// <summary>
/// What sending a new movement answers when it got no answer and was kept on the device to be sent later (D6): a
/// success for the form (it closes, the movement saved for now; 202, accepted to be processed later), told apart with
/// <c>is</c>. The server never answers it: only <see cref="OutboxSender.AddAsync"/> makes one.
/// </summary>
public sealed record KeptOnDevice() : Shell.ApiResult(HttpStatusCode.Accepted);
