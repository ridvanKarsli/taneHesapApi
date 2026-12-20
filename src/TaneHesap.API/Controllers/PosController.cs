using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaneHesap.Application.Common.Interfaces;
using TaneHesap.Application.Pos;

namespace TaneHesap.API.Controllers;

/// <summary>
/// Tam ekran kasa: gün başı/sonu, masa ekranı, adisyon ve ödeme. Kasa hesabı (Cashier) ve işletme sahibi kullanır.
/// bkz. Proje Raporu bölüm 3.17.
/// </summary>
[ApiController]
[Route("api/pos")]
[Authorize(Roles = "Admin,Cashier")]
public class PosController : ControllerBase
{
    private readonly IPosWorkPeriodService _workPeriods;
    private readonly IPosTicketService _tickets;
    private readonly IPosMenuService _menu;
    private readonly ICurrentUserService _currentUserService;

    public PosController(IPosWorkPeriodService workPeriods, IPosTicketService tickets, IPosMenuService menu, ICurrentUserService currentUserService)
    {
        _workPeriods = workPeriods;
        _tickets = tickets;
        _menu = menu;
        _currentUserService = currentUserService;
    }

    private Guid BusinessId => _currentUserService.BusinessId!.Value;
    private Guid UserId => _currentUserService.UserId!.Value;

    // --- Gün başı / gün sonu ---

    [HttpGet("status")]
    public async Task<ActionResult<PosStatusDto>> GetStatus(CancellationToken ct)
        => Ok(await _workPeriods.GetStatusAsync(BusinessId, ct));

    [HttpPost("work-period/start")]
    public async Task<ActionResult<PosWorkPeriodDto>> StartPeriod(CancellationToken ct)
        => Ok(await _workPeriods.StartAsync(BusinessId, UserId, ct));

    [HttpPost("work-period/end")]
    public async Task<ActionResult<PosWorkPeriodDto>> EndPeriod(CancellationToken ct)
        => Ok(await _workPeriods.EndAsync(BusinessId, UserId, ct));

    [HttpGet("day-summary")]
    public async Task<ActionResult<PosDaySummaryDto>> GetDaySummary([FromQuery] DateOnly date, CancellationToken ct)
        => Ok(await _workPeriods.GetDaySummaryAsync(BusinessId, date, ct));

    // --- Masa ekranı ve menü ---

    [HttpGet("floor")]
    public async Task<ActionResult<PosFloorDto>> GetFloor(CancellationToken ct)
        => Ok(await _tickets.GetFloorAsync(BusinessId, ct));

    [HttpGet("menu")]
    public async Task<ActionResult<List<PosMenuItemDto>>> GetMenu(CancellationToken ct)
        => Ok(await _menu.GetMenuAsync(BusinessId, ct));

    // --- Adisyon ---

    [HttpGet("tickets/{id:guid}")]
    public async Task<ActionResult<PosTicketDto>> GetTicket(Guid id, CancellationToken ct)
        => Ok(await _tickets.GetAsync(BusinessId, id, ct));

    [HttpPost("tickets")]
    public async Task<ActionResult<PosTicketDto>> Open([FromBody] OpenTicketRequest request, CancellationToken ct)
        => Ok(await _tickets.OpenAsync(BusinessId, request, UserId, ct));

    [HttpPost("tickets/{id:guid}/lines")]
    public async Task<ActionResult<PosTicketDto>> AddLines(Guid id, [FromBody] AddTicketLinesRequest request, CancellationToken ct)
        => Ok(await _tickets.AddLinesAsync(BusinessId, id, request, UserId, ct));

    [HttpPost("tickets/{id:guid}/lines/{lineId:guid}/void")]
    public async Task<ActionResult<PosTicketDto>> VoidLine(Guid id, Guid lineId, [FromBody] ChangeLineStatusRequest request, CancellationToken ct)
        => Ok(await _tickets.VoidLineAsync(BusinessId, id, lineId, request, UserId, ct));

    [HttpPost("tickets/{id:guid}/lines/{lineId:guid}/gift")]
    public async Task<ActionResult<PosTicketDto>> GiftLine(Guid id, Guid lineId, [FromBody] ChangeLineStatusRequest request, CancellationToken ct)
        => Ok(await _tickets.GiftLineAsync(BusinessId, id, lineId, request, UserId, ct));

    [HttpPost("tickets/{id:guid}/lines/{lineId:guid}/restore")]
    public async Task<ActionResult<PosTicketDto>> RestoreLine(Guid id, Guid lineId, CancellationToken ct)
        => Ok(await _tickets.RestoreLineAsync(BusinessId, id, lineId, UserId, ct));

    [HttpPut("tickets/{id:guid}/discount")]
    public async Task<ActionResult<PosTicketDto>> SetDiscount(Guid id, [FromBody] SetDiscountRequest request, CancellationToken ct)
        => Ok(await _tickets.SetDiscountAsync(BusinessId, id, request, UserId, ct));

    [HttpPut("tickets/{id:guid}/info")]
    public async Task<ActionResult<PosTicketDto>> UpdateInfo(Guid id, [FromBody] UpdateTicketInfoRequest request, CancellationToken ct)
        => Ok(await _tickets.UpdateInfoAsync(BusinessId, id, request, UserId, ct));

    [HttpPost("tickets/{id:guid}/bill-printed")]
    public async Task<ActionResult<PosTicketDto>> MarkBillPrinted(Guid id, CancellationToken ct)
        => Ok(await _tickets.MarkBillPrintedAsync(BusinessId, id, UserId, ct));

    [HttpPost("tickets/{id:guid}/move")]
    public async Task<ActionResult<PosTicketDto>> Move(Guid id, [FromBody] MoveTicketRequest request, CancellationToken ct)
        => Ok(await _tickets.MoveAsync(BusinessId, id, request, UserId, ct));

    [HttpPost("tickets/{id:guid}/merge")]
    public async Task<ActionResult<PosTicketDto>> Merge(Guid id, [FromBody] MergeTicketRequest request, CancellationToken ct)
        => Ok(await _tickets.MergeAsync(BusinessId, id, request, UserId, ct));

    [HttpPost("tickets/{id:guid}/split")]
    public async Task<ActionResult<PosTicketDto>> Split(Guid id, [FromBody] SplitTicketRequest request, CancellationToken ct)
        => Ok(await _tickets.SplitAsync(BusinessId, id, request, UserId, ct));

    [HttpPost("tickets/{id:guid}/payments")]
    public async Task<ActionResult<PosTicketDto>> AddPayment(Guid id, [FromBody] AddPaymentRequest request, CancellationToken ct)
        => Ok(await _tickets.AddPaymentAsync(BusinessId, id, request, UserId, ct));

    [HttpDelete("tickets/{id:guid}/payments/{paymentId:guid}")]
    public async Task<ActionResult<PosTicketDto>> RemovePayment(Guid id, Guid paymentId, CancellationToken ct)
        => Ok(await _tickets.RemovePaymentAsync(BusinessId, id, paymentId, UserId, ct));

    [HttpPost("tickets/{id:guid}/close")]
    public async Task<ActionResult<PosTicketDto>> Close(Guid id, CancellationToken ct)
        => Ok(await _tickets.CloseAsync(BusinessId, id, UserId, ct));
}
