using HrmApi.Application.Common.Interfaces;
using HrmApi.Application.DTOs.Mobile;
using HrmApi.Application.DTOs.Salary;
using HrmApi.Application.Features.Salaries;
using HrmApi.Application.Features.Salaries.Queries;
using MediatR;

namespace HrmApi.Application.Features.Mobile
{
    public class GetMyPayslipHtmlQuery : MobilePayslipHtmlRequest, IRequest<MobilePayslipHtmlDto> { }

    public class GetMyPayslipHtmlQueryHandler : IRequestHandler<GetMyPayslipHtmlQuery, MobilePayslipHtmlDto>
    {
        private readonly IMediator _mediator;
        private readonly ICurrentUserService _currentUser;

        public GetMyPayslipHtmlQueryHandler(IMediator mediator, ICurrentUserService currentUser)
        {
            _mediator = mediator;
            _currentUser = currentUser;
        }

        public async Task<MobilePayslipHtmlDto> Handle(GetMyPayslipHtmlQuery request, CancellationToken cancellationToken)
        {
            if (!_currentUser.EmployeeId.HasValue || _currentUser.EmployeeId == Guid.Empty)
            {
                throw new BusinessException("Tài khoản chưa gắn nhân viên.");
            }

            SalaryDto detail = await _mediator.Send(new GetMySalaryDetailQuery
            {
                Id = request.Id,
                Year = request.Year,
                Month = request.Month,
            }, cancellationToken)
                ?? throw new BusinessException("Không tìm thấy phiếu lương.");

            return new MobilePayslipHtmlDto
            {
                SalaryId = detail.Id,
                Html = PayslipHtml.Render(detail),
            };
        }
    }
}
