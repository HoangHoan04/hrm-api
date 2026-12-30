namespace HrmApi.Application.Common.Exceptions
{
    /// <summary>Nhà cung cấp từ chối tin. Permanent: gửi lại cũng không được (sai số điện thoại, sai mẫu).</summary>
    public class MessageSendException(string message, bool permanent = false) : BusinessException(message)
    {
        public bool Permanent { get; } = permanent;
    }
}
