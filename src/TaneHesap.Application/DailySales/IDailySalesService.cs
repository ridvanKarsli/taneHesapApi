namespace TaneHesap.Application.DailySales;

/// <summary>
/// Gün sonu kapanışı = günün Excel'lerini (Kasa, Yemeksepeti, Uber) yüklemek. Satış satırları kaydedilir;
/// satılan ürünler reçeteye göre stoktan otomatik düşer, gelir kasaya yazılır, komisyonlar gider olur
/// (IDailySalesSideEffect implementasyonları). Dükkân içi gerçek nakit/kart geliri ayrıca Gelir Doğrulama ile girilir
/// (bkz. IIncomeVerificationService).
/// </summary>
public interface IDailySalesService
{
    /// <summary>
    /// Satış satırlarını doğrular (DishSize/Platform var mı vb.), geçerli olanları kaydeder ve
    /// bir ExcelImportLog oluşturur. Geçersiz satırlar atlanır ve hata listesinde döner.
    /// </summary>
    Task<ImportDailySalesResult> ImportAsync(Guid businessId, ImportDailySalesRequest request, Guid importedByUserId, CancellationToken ct = default);

    Task<List<DailySalesEntryDto>> GetByDateAsync(Guid businessId, DateOnly date, CancellationToken ct = default);

    /// <summary>
    /// Yanlış girilmiş tek bir satış satırını siler; o günün platform komisyonu gideri yeniden hesaplanır.
    /// Gün sonu kapanışı zaten yapıldıysa fire raporu kapanış yeniden gönderilince güncellenir.
    /// </summary>
    Task DeleteEntryAsync(Guid businessId, Guid entryId, Guid deletedByUserId, CancellationToken ct = default);

    /// <summary>
    /// Bir günün dosyayla yüklenmiş tüm satış satırlarını siler (örn. aynı dosya iki kez yüklendiyse); kasadan (adisyonlardan)
    /// gelen satırlar kalır. Silinen satır sayısını döner.
    /// </summary>
    Task<int> DeleteByDateAsync(Guid businessId, DateOnly date, Guid deletedByUserId, CancellationToken ct = default);

    /// <summary>O gün için sistemin (reçete × satış adedi) hesapladığı beklenen gelir ve malzeme tüketimi.</summary>
    Task<ExpectedDaySummaryDto> GetExpectedSummaryAsync(Guid businessId, DateOnly date, CancellationToken ct = default);

    /// <summary>Aralıktaki her gün ve kaynak (kanal + platform) için yüklenmiş satış özeti; yüklenmemiş gün-kaynaklar listede yoktur.</summary>
    Task<List<DailySalesUploadDto>> GetUploadsAsync(Guid businessId, DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
}
