using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TaneHesap.Application.Common.Interfaces;
using TaneHesap.Application.Pos;

namespace TaneHesap.API.Controllers;

/// <summary>
/// Kasa yönetimi (işletme sahibi): modülü açma, kasa hesabı, salon/masa tanımları ve kapanmış adisyonlar.
/// bkz. Proje Raporu bölüm 3.17.
/// </summary>
[ApiController]
[Route("api/pos-settings")]
[Authorize(Roles = "Admin")]
public class PosSettingsController : ControllerBase
{
    private readonly IPosSettingsService _settings;
    private readonly IDiningLayoutService _layout;
    private readonly IPosTicketService _tickets;
    private readonly ICurrentUserService _currentUserService;

    public PosSettingsController(IPosSettingsService settings, IDiningLayoutService layout, IPosTicketService tickets, ICurrentUserService currentUserService)
    {
        _settings = settings;
        _layout = layout;
        _tickets = tickets;
        _currentUserService = currentUserService;
    }

    private Guid BusinessId => _currentUserService.BusinessId!.Value;
    private Guid UserId => _currentUserService.UserId!.Value;

    [HttpGet]
    public async Task<ActionResult<PosSettingsDto>> Get(CancellationToken ct)
        => Ok(await _settings.GetAsync(BusinessId, ct));

    [HttpPut("enabled")]
    public async Task<ActionResult<PosSettingsDto>> SetEnabled([FromBody] SetPosEnabledRequest request, CancellationToken ct)
        => Ok(await _settings.SetEnabledAsync(BusinessId, request.IsEnabled, ct));

    [HttpPut("cashier")]
    public async Task<ActionResult<PosSettingsDto>> SaveCashier([FromBody] SaveCashierAccountRequest request, CancellationToken ct)
        => Ok(await _settings.SaveCashierAccountAsync(BusinessId, request, ct));

    // --- Salon / masa ---

    [HttpGet("layout")]
    public async Task<ActionResult<List<DiningAreaDto>>> GetLayout(CancellationToken ct)
        => Ok(await _layout.GetAllAsync(BusinessId, ct));

    [HttpPost("areas")]
    public async Task<ActionResult<DiningAreaDto>> CreateArea([FromBody] SaveDiningAreaRequest request, CancellationToken ct)
        => Ok(await _layout.CreateAreaAsync(BusinessId, request, UserId, ct));

    [HttpPut("areas/{id:guid}")]
    public async Task<ActionResult<DiningAreaDto>> UpdateArea(Guid id, [FromBody] SaveDiningAreaRequest request, CancellationToken ct)
        => Ok(await _layout.UpdateAreaAsync(BusinessId, id, request, UserId, ct));

    [HttpDelete("areas/{id:guid}")]
    public async Task<IActionResult> DeleteArea(Guid id, CancellationToken ct)
    {
        await _layout.DeleteAreaAsync(BusinessId, id, ct);
        return NoContent();
    }

    [HttpPost("tables")]
    public async Task<ActionResult<DiningTableDto>> CreateTable([FromBody] SaveDiningTableRequest request, CancellationToken ct)
        => Ok(await _layout.CreateTableAsync(BusinessId, request, UserId, ct));

    [HttpPost("tables/bulk")]
    public async Task<ActionResult<List<DiningTableDto>>> BulkCreateTables([FromBody] BulkCreateTablesRequest request, CancellationToken ct)
        => Ok(await _layout.BulkCreateTablesAsync(BusinessId, request, UserId, ct));

    [HttpPut("tables/{id:guid}")]
    public async Task<ActionResult<DiningTableDto>> UpdateTable(Guid id, [FromBody] SaveDiningTableRequest request, CancellationToken ct)
        => Ok(await _layout.UpdateTableAsync(BusinessId, id, request, UserId, ct));

    [HttpDelete("tables/{id:guid}")]
    public async Task<IActionResult> DeleteTable(Guid id, CancellationToken ct)
    {
        await _layout.DeleteTableAsync(BusinessId, id, ct);
        return NoContent();
    }

    // --- Kapanmış adisyonlar ---

    [HttpGet("tickets")]
    public async Task<ActionResult<List<PosTicketDto>>> GetHistory([FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(await _tickets.GetHistoryAsync(BusinessId, fromDate, toDate, ct));
}
