using Delobytes.App.Backend.Contracts.Errors;

namespace Delobytes.App.Backend.Billing.Contracts.Errors;

/// <summary>
/// Machine-readable Billing error codes shared with modules that enforce subscription access.
/// </summary>
public static class BillingErrorCodes
{
    public static readonly ErrorCode SubscriptionInactive = new ErrorCode(
        "billing.subscription.inactive",
        402,
        "Доступ к сервису приостановлен: выберите тариф и оплатите счёт.");

    public static readonly ErrorCode SubscriptionNotSuspended = new ErrorCode(
        "billing.subscription.not_suspended",
        409,
        "Подписка не находится в приостановленном состоянии.");

    public static readonly ErrorCode SubscriptionHasNoActivePeriod = new ErrorCode(
        "billing.subscription.no_active_period",
        409,
        "Нельзя возобновить подписку без оплаченного активного периода.");

    public static readonly ErrorCode PlanNotFound = new ErrorCode(
        "billing.plan.not_found",
        404,
        "Тариф не найден.");

    public static readonly ErrorCode PlanNotPurchasable = new ErrorCode(
        "billing.plan.not_purchasable",
        422,
        "Этот тариф недоступен для покупки.");

    public static readonly ErrorCode InvoiceNotFound = new ErrorCode(
        "billing.invoice.not_found",
        404,
        "Счёт не найден.");

    public static readonly ErrorCode InvoiceOpenExists = new ErrorCode(
        "billing.invoice.open_exists",
        409,
        "У аккаунта уже есть неоплаченный счёт. Отмените его, чтобы выставить новый.");

    public static readonly ErrorCode InvoiceAlreadyPaid = new ErrorCode(
        "billing.invoice.already_paid",
        409,
        "Счёт уже оплачен.");

    public static readonly ErrorCode InvoiceAlreadyCanceled = new ErrorCode(
        "billing.invoice.already_canceled",
        409,
        "Счёт уже отменён.");

    public static readonly ErrorCode InvoiceNotCancelable = new ErrorCode(
        "billing.invoice.not_cancelable",
        409,
        "Отменить можно только неоплаченный счёт.");

    public static readonly ErrorCode BuyerRequisitesIncomplete = new ErrorCode(
        "billing.invoice.buyer_requisites_incomplete",
        422,
        "Не удалось получить реквизиты покупателя для выставления счёта.");

    public static readonly ErrorCode SellerRequisitesIncomplete = new ErrorCode(
        "billing.invoice.seller_requisites_incomplete",
        503,
        "Выставление счёта временно недоступно: реквизиты продавца не заполнены.");

    public static readonly ErrorCode ActNotAvailable = new ErrorCode(
        "billing.invoice.act_not_available",
        409,
        "Акт доступен только после подтверждения оплаты счёта.");

    public static readonly ErrorCode SubscriptionNotFound = new ErrorCode(
        "billing.subscription.not_found",
        404,
        "Подписка аккаунта не найдена.");
}
