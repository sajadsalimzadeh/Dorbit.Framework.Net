namespace Dorbit.Framework;

public enum FrameworkErrors
{
    CaptchaSizeIsTooLarge,
    CaptchaNotCorrect,
    CaptchaNotSet,
    TooMuchRequest,
    ServerError,
    UnAuthorize,
    AuthenticationFailed,
    EntityIsReadonly,
    EntityIsUnDeletable,
    TransactionRollback,
    SendMessageFailed,
    AesKeySizeIsInvalid,
    AesKeySizeMostEqualIvSize,
    MeliPayamakNeedPasswordAsProtectedPropertyInSetting,
    KavenegarNeedApiKeyAsProtectedPropertyInSetting,
    EntityNotFound,
    MaxSizeOverflow,
    QueryIsInvalid,
    QueryIsTooComplex,
    FilePathIsInvalid,
    FileTypeIsNotAllowed,
    InvalidIpAddress,
    JiraRequestIsInvalid,
    ServiceResultNullOrEmpty,
    SettingNotFound,
    SettingKeyTypeNotFound,
    ApiKeyNotFound
}