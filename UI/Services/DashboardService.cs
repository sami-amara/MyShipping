using Business.Contracts;
using Business.Contracts.Dashboard;
using Business.DTOS;
using DataAccessLayer.DbContext;
using Microsoft.EntityFrameworkCore;

namespace UI.Services;

public class DashboardService : IDashboardService
{
    private readonly ShippingContext _context;
    private readonly IUserService _userService;

    public DashboardService(ShippingContext context, IUserService userService)
    {
        _context = context;
        _userService = userService;
    }

    /// <summary>
    /// Builds the admin dashboard numbers. Errors are not swallowed here:
    /// the controller decides what the admin sees if loading fails.
    /// </summary>
    public async Task<DashboardDto> GetDashboardDataAsync()
    {
        var dashboard = new DashboardDto();

        var now = DateTime.Now;
        var startOfThisMonth = new DateTime(now.Year, now.Month, 1);
        var startOfLastMonth = startOfThisMonth.AddMonths(-1);
        var startOfChartRange = now.Date.AddDays(-29); // 30 calendar days including today

        // Shipments that still exist. Soft-deleted ones are not counted anywhere on the dashboard.
        var shipments = _context.TbShippments
            .Where(s => !s.IsDeleted && s.CurrentState != 0); // 0 = Deleted

        // Completed payments only (TransactionStatus 1 = Completed)
        var completedPayments = _context.TbPaymentTransactions
            .Where(p => !p.IsDeleted && p.TransactionStatus == 1);

        // ========================================
        // STATISTICS CARDS
        // ========================================

        dashboard.TotalShipmentsThisMonth = await shipments
            .CountAsync(s => s.CreatedDate >= startOfThisMonth);

        var shipmentsLastMonth = await shipments
            .CountAsync(s => s.CreatedDate >= startOfLastMonth && s.CreatedDate < startOfThisMonth);

        dashboard.ShipmentsChangePercentage = ChangePercent(dashboard.TotalShipmentsThisMonth, shipmentsLastMonth);

        dashboard.TotalRevenueThisMonth = await completedPayments
            .Where(p => p.CreatedDate >= startOfThisMonth)
            .SumAsync(p => (decimal?)p.TotalAmount) ?? 0;

        var revenueLastMonth = await completedPayments
            .Where(p => p.CreatedDate >= startOfLastMonth && p.CreatedDate < startOfThisMonth)
            .SumAsync(p => (decimal?)p.TotalAmount) ?? 0;

        dashboard.RevenueChangePercentage = ChangePercent(dashboard.TotalRevenueThisMonth, revenueLastMonth);

        dashboard.TotalUsers = (await _userService.GetAllUsersAsync()).Count();

        // Approved(3), ReadyForShipping(4) and Shipped(5): still on their way to the customer
        dashboard.ActiveShipments = await shipments
            .CountAsync(s => s.CurrentState >= 3 && s.CurrentState <= 5);

        // ========================================
        // CHART DATA
        // ========================================
        // Every one of the last 30 days, so the shipments and revenue lines share the same dates.
        var chartDays = Enumerable.Range(0, 30).Select(i => startOfChartRange.AddDays(i)).ToList();

        var shipmentsByDay = (await shipments
                .Where(s => s.CreatedDate >= startOfChartRange)
                .GroupBy(s => s.CreatedDate.Date)
                .Select(g => new { Date = g.Key, Count = g.Count() })
                .ToListAsync())
            .ToDictionary(x => x.Date, x => x.Count);

        var revenueByDay = (await completedPayments
                .Where(p => p.CreatedDate >= startOfChartRange)
                .GroupBy(p => p.CreatedDate.Date)
                .Select(g => new { Date = g.Key, Revenue = g.Sum(p => p.TotalAmount) })
                .ToListAsync())
            .ToDictionary(x => x.Date, x => x.Revenue);

        dashboard.ShipmentsPerDay = chartDays.ToDictionary(d => d, d => shipmentsByDay.GetValueOrDefault(d));
        dashboard.RevenuePerDay = chartDays.ToDictionary(d => d, d => revenueByDay.GetValueOrDefault(d));
       

        var shipmentsByStatus = await shipments
            .GroupBy(s => s.CurrentState)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync();

        dashboard.ShipmentsByStatus = shipmentsByStatus
            .GroupBy(x => GetStatusName(x.Status))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Count));

        var topCities = await shipments
            .Where(s => s.Receiver != null && s.Receiver.City != null)
            .GroupBy(s => s.Receiver.City.CityEname ?? "Unknown")
            .Select(g => new { City = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .Take(5)
            .ToListAsync();

        dashboard.TopDestinationCities = topCities
            .GroupBy(x => x.City)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Count));

        // ========================================
        // RECENT ACTIVITY
        // ========================================

        var recentShipments = await shipments
            .Include(s => s.Sender)
            .Include(s => s.Receiver)
            .OrderByDescending(s => s.CreatedDate)
            .Take(5)
            .ToListAsync();

        dashboard.RecentShipments = recentShipments.Select(s => new ShippmentDto
        {
            Id = s.Id,
            CreatedDate = s.CreatedDate,
            ShippingDate = s.ShippingDate,
            CurrentState = s.CurrentState,
            Status = GetStatusName(s.CurrentState),
            UserSender = s.Sender != null ? new UserSenderDto { SenderName = s.Sender.SenderName } : null,
            UserReceiver = s.Receiver != null ? new UserReceiverDto { ReceiverName = s.Receiver.ReceiverName } : null
        }).ToList();

        var recentPayments = await _context.TbPaymentTransactions
            .Where(p => !p.IsDeleted)
            .OrderByDescending(p => p.CreatedDate)
            .Take(5)
            .Select(p => new
            {
                p.Id,
                p.ShipmentId,
                p.TotalAmount,
                p.TransactionStatus,
                p.CreatedDate,
                p.ProviderName,
                TrackingNumber = p.Shipment != null ? p.Shipment.TrackingNumber : null
            })
            .ToListAsync();

        dashboard.RecentPayments = recentPayments.Select(p => new PaymentTransactionDto
        {
            Id = p.Id,
            ShipmentId = p.ShipmentId,
            TotalAmount = p.TotalAmount,
            TransactionStatus = p.TransactionStatus,
            CreatedDate = p.CreatedDate,
            PaymentMethodName = p.ProviderName,
            ShipmentTrackingNumber = p.TrackingNumber?.ToString("F0")
        }).ToList();

        // ========================================
        // ADDITIONAL METRICS
        // ========================================

        dashboard.TotalShipmentsAllTime = await shipments.CountAsync();
        dashboard.TotalRevenueAllTime = await completedPayments.SumAsync(p => (decimal?)p.TotalAmount) ?? 0;

        dashboard.AverageShipmentValue = dashboard.TotalShipmentsAllTime > 0
            ? dashboard.TotalRevenueAllTime / dashboard.TotalShipmentsAllTime
            : 0;

        dashboard.CompletedShipments = await shipments.CountAsync(s => s.CurrentState == 6);                         // Delivered
        dashboard.PendingShipments = await shipments.CountAsync(s => s.CurrentState == 1 || s.CurrentState == 2);    // Created or Updated

        return dashboard;
    }

    // Percentage change against last month. Null when last month had no data,
    // because "up 100%" from zero would be misleading.
    private static decimal? ChangePercent(decimal current, decimal previous)
        => previous > 0 ? Math.Round((current - previous) / previous * 100, 1) : null;

    private static string GetStatusName(int statusCode) => statusCode switch
    {
        0 => "Deleted",
        1 => "Created",
        2 => "Updated",
        3 => "Approved",
        4 => "Ready For Shipping",
        5 => "Shipped",
        6 => "Delivered",
        7 => "Cancelled",
        8 => "Returned",
        9 => "Refunded",
        _ => "Unknown"
    };
}




