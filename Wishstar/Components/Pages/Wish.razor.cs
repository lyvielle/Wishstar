using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Wishstar.Components.Shared;
using Wishstar.Models;
using Wishstar.Services;
using static Wishstar.Services.Text;

namespace Wishstar.Components.Pages {
    public partial class Wish {
        private sealed record UploadResult(bool Ok, string? FileName, string? Error);
        private sealed record ImportResult(bool Ok, string? Error, string? Name, string? FullTitle, double? Price, string? Currency, string? FileName);

        [Parameter] public int? WishId { get; set; }

        private WishDatabase Database { get; } = WishDatabase.Load();

        private WishItem? _wish;
        private Models.Vendor[] _vendors = [];
        private WishCategory[] _categories = [];
        private User[] _users = [];
        private bool _allVendors;
        private bool _allCategories;
        private ElementReference _vendorSelect;
        private ElementReference _categorySelect;
        private ElementReference? _reopen;
        private const string ShowAll = "all";
        private ElementReference _fileInput;
        private ElementReference _screenshotInput;
        private ConfirmDialog? _confirm;
        private readonly HashSet<string> _uploadedImages = [];

        private string? _error;
        private bool _notFound;
        private bool _saving;
        private bool _uploading;
        private bool _importing;
        private string? _importNotice;
        private bool _pasteChoice;
        private DotNetObjectReference<Wish>? _selfRef;

        private bool IsEdit => WishId.HasValue;
        private bool HasImage => !string.IsNullOrWhiteSpace(_wish?.ImageName);
        private string DraftKey => WishId?.ToString() ?? "new";

        private CurrencyType Currency { get; set; } = CurrencyType.EUR;

        // Kept as typed ("23.10" stays "23.10"); "," and "." both work as decimal point.
        private string _priceText = string.Empty;
        private bool _priceDirty;
        private string PriceText {
            get => _priceText;
            set {
                _priceText = value;
                _priceDirty = true;
            }
        }

        private double PriceAmount {
            get => TryParsePrice(_priceText, out double amount) ? amount : 0;
            set {
                _priceText = FormatPrice(value);
                _priceDirty = true;
            }
        }

        private static string FormatPrice(double amount) => amount.ToString(amount % 1 == 0 ? "0" : "0.00", CultureInfo.CurrentCulture);

        internal static bool TryParsePrice(string? text, out double amount) =>
            double.TryParse((text ?? string.Empty).Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);

        /// <summary>Vendors for the chosen category (unassigned vendors fit every category), unless "Show all" was picked.</summary>
        private Models.Vendor[] VisibleVendors => _allVendors || _wish == null || _wish.CategoryId == WishCategory.GetUncategorized().CategoryId
            ? _vendors
            : [.. _vendors.Where(v => v.CategoryIds.Count == 0 || v.CategoryIds.Contains(_wish.CategoryId) || v.VendorId == _wish.VendorId)];

        /// <summary>Categories the chosen vendor has assigned (plus "Uncategorized"), unless it has none or "Show all" was picked.</summary>
        private WishCategory[] VisibleCategories => _allCategories || _wish == null || _vendors.FirstOrDefault(v => v.VendorId == _wish.VendorId) is not { CategoryIds.Count: > 0 } vendor
            ? _categories
            : [.. _categories.Where(c => c.CategoryId == WishCategory.GetUncategorized().CategoryId || vendor.CategoryIds.Contains(c.CategoryId) || c.CategoryId == _wish.CategoryId)];

        protected override void OnInitialized() {
            if (Session.User is not { } user) {
                NavigationManager.RedirectToLogin();
                return;
            }

            LoadLists();
            Currency = user.PreferredCurrency;

            if (Drafts.TryTake(DraftKey, out WishItem draft, out double price, out CurrencyType currency, out int? vendorId, out int? categoryId)) {
                // Coming back from creating a vendor/category: restore what was typed and select the new entry.
                _wish = draft;
                Currency = currency;
                PriceAmount = price;
                if (vendorId is int v) _wish.VendorId = v;
                if (categoryId is int c) _wish.CategoryId = c;
                return;
            }

            if (WishId is int id) {
                var existing = Database.GetWishById(id);
                if (existing == null) {
                    _notFound = true;
                    return;
                }

                _wish = (WishItem)existing.Clone();
                _priceText = FormatPrice(Math.Round(_wish.ItemPrice.GetPrice(Currency), 2));
            } else {
                _wish = WishItem.CreateDefault(user.UserId);
            }
        }

        protected override async Task OnAfterRenderAsync(bool firstRender) {
            if (firstRender && _wish != null) {
                _selfRef = DotNetObjectReference.Create(this);
                await JS.InvokeVoidAsync("wishstar.paste.listen", _selfRef);
            }

            if (_reopen is { } select) {
                // "Show all" was picked: open the now complete list again.
                _reopen = null;
                await JS.InvokeVoidAsync("wishstar.picker.open", select);
            }
        }

        /// <summary>Called by the page's paste listener when an image was pasted (Ctrl+V).</summary>
        [JSInvokable]
        public async Task OnImagePasted() {
            if (_wish == null || _uploading || _importing || _saving) {
                return;
            }

            if (IsEdit) {
                // Import is only offered for new wishes, so a pasted image can only be the photo.
                await UsePastedAsync(import: false);
            } else {
                _pasteChoice = true;
            }

            StateHasChanged();
        }

        private async Task UsePastedAsync(bool import) {
            _pasteChoice = false;
            if (!await JS.InvokeAsync<bool>("wishstar.paste.attach", import ? _screenshotInput : _fileInput)) {
                return;
            }

            await (import ? OnScreenshotSelectedAsync() : OnFileSelectedAsync());
        }

        public async ValueTask DisposeAsync() {
            try {
                await JS.InvokeVoidAsync("wishstar.paste.stop");
            } catch (JSDisconnectedException) {
                // Circuit is gone, and the listener with it.
            }

            _selfRef?.Dispose();
        }

        private void LoadLists() {
            _vendors = [.. Database.GetVendors().OrderBy(v => v.VendorId != Models.Vendor.GetUnspecified().VendorId).ThenBy(v => v.VendorName, StringComparer.CurrentCultureIgnoreCase)];
            _users = [.. Database.GetUsers().Where(u => u.IsApproved).OrderBy(u => u.UserId != Session.User?.UserId).ThenBy(u => u.Username, StringComparer.CurrentCultureIgnoreCase)];
            _categories = [.. Database.GetCategories().OrderBy(c => c.CategoryId != WishCategory.GetUncategorized().CategoryId).ThenBy(c => c.CategoryName, StringComparer.CurrentCultureIgnoreCase)];
        }

        /// <summary>Pre-fills name, price and photo from a shop screenshot. Nothing is saved until the user saves.</summary>
        private async Task OnScreenshotSelectedAsync() {
            if (_wish == null) {
                return;
            }

            _importing = true;
            _error = null;
            _importNotice = null;
            StateHasChanged();

            try {
                var result = await JS.InvokeAsync<ImportResult>("wishstar.upload.screenshotFromInput", TimeSpan.FromMinutes(3), _screenshotInput);
                if (!result.Ok) {
                    _error = result.Error;
                    return;
                }

                var filled = new List<string>();
                var missing = new List<string>();

                if (!string.IsNullOrWhiteSpace(result.Name)) {
                    _wish.ItemName = result.Name;
                    filled.Add(T("name"));
                } else {
                    missing.Add(T("name"));
                }

                // Keep the complete shop title, it often holds details like size or color.
                if (!string.IsNullOrWhiteSpace(result.FullTitle) && result.FullTitle != result.Name && string.IsNullOrWhiteSpace(_wish.ItemDescription)) {
                    _wish.ItemDescription = result.FullTitle.Length > WishService.MaxDescriptionLength
                        ? result.FullTitle[..WishService.MaxDescriptionLength]
                        : result.FullTitle;
                }

                if (result.Price is double price) {
                    PriceAmount = price;
                    if (Enum.TryParse(result.Currency, out CurrencyType currency)) {
                        Currency = currency;
                    }

                    filled.Add(T("price"));
                } else {
                    missing.Add(T("price"));
                }

                if (!string.IsNullOrEmpty(result.FileName)) {
                    if (_uploadedImages.Contains(_wish.ImageName) && !Database.IsImageReferenced(_wish.ImageName)) {
                        ImageStore.Delete(_wish.ImageName);
                    }

                    _wish.ImageName = result.FileName;
                    _uploadedImages.Add(result.FileName);
                    filled.Add(T("photo"));
                } else {
                    missing.Add(T("photo"));
                }

                _importNotice = filled.Count == 0
                    ? T("Nothing could be recognized in this screenshot. Please fill in the wish manually.")
                    : T(filled.Count == 1 ? "Filled in {0} from the screenshot. Please check it" : "Filled in {0} from the screenshot. Please check them", JoinList(filled))
                        + (missing.Count > 0 ? T(" and add the {0}", JoinList(missing)) : string.Empty)
                        + T(", then add the product link.");
            } catch (Exception ex) when (ex is JSException or TaskCanceledException) {
                _error = T("The screenshot could not be read. Please try again.");
            } finally {
                _importing = false;
            }
        }

        private string UserName(int userId) => Database.GetUserById(userId)?.Username ?? T("someone");

        private static string JoinList(List<string> items) {
            return items.Count <= 1 ? string.Join(string.Empty, items) : $"{string.Join(", ", items[..^1])} {T("and")} {items[^1]}";
        }

        private void OnVendorChanged(ChangeEventArgs e) {
            if (_wish == null) return;
            if (e.Value?.ToString() == ShowAll) {
                _allVendors = true;
                _reopen = _vendorSelect;
            } else if (int.TryParse(e.Value?.ToString(), out int id)) {
                _wish.VendorId = id;
            }
        }

        private void OnCategoryChanged(ChangeEventArgs e) {
            if (_wish == null) return;
            if (e.Value?.ToString() == ShowAll) {
                _allCategories = true;
                _reopen = _categorySelect;
            } else if (int.TryParse(e.Value?.ToString(), out int id)) {
                _wish.CategoryId = id;
            }
        }

        private void OnCurrencyChanged(ChangeEventArgs e) {
            if (Enum.TryParse(e.Value?.ToString(), out CurrencyType currency)) {
                // The entered amount is kept and interpreted in the newly selected currency.
                Currency = currency;
                _priceDirty = true;
            }
        }

        private async Task OnFileSelectedAsync() {
            if (_wish == null) {
                return;
            }

            _uploading = true;
            _error = null;
            StateHasChanged();

            try {
                var result = await JS.InvokeAsync<UploadResult>("wishstar.upload.fromInput", TimeSpan.FromMinutes(3), _fileInput);
                if (result.Ok && !string.IsNullOrEmpty(result.FileName)) {
                    // Replacing a photo uploaded a moment ago: that one is not needed anymore.
                    if (_uploadedImages.Contains(_wish.ImageName) && !Database.IsImageReferenced(_wish.ImageName)) {
                        ImageStore.Delete(_wish.ImageName);
                    }

                    _wish.ImageName = result.FileName;
                    _uploadedImages.Add(result.FileName);
                } else if (result.Error != null) {
                    _error = result.Error;
                }
            } catch (Exception ex) when (ex is JSException or TaskCanceledException) {
                _error = T("The photo could not be uploaded. Please try again.");
            } finally {
                _uploading = false;
            }
        }

        private async Task SaveAsync() {
            if (_wish == null || _saving || _uploading || Session.User is not { } user) {
                return;
            }

            _error = null;
            if (_priceDirty) {
                if (!TryParsePrice(_priceText, out double amount)) {
                    _error = T("Please enter a valid price.");
                    await ScrollToTopAsync();
                    return;
                }

                _wish.ItemPrice = new Price(Math.Round(amount, 2), Currency);
            }

            _saving = true;

            var result = IsEdit ? WishService.UpdateWish(_wish, user) : WishService.AddWish(_wish, user);
            if (!result.Success) {
                _error = result.Error;
                _saving = false;
                await ScrollToTopAsync();
                return;
            }

            Drafts.Clear();
            await GoBackAsync();
        }

        private Task ConfirmDelete(MouseEventArgs e) {
            if (_wish == null || _confirm == null) {
                return Task.CompletedTask;
            }

            return _confirm.Show(T("\"{0}\" will be removed from the wishlist. This cannot be undone.", _wish.ItemName), async () => {
                if (Session.User is not { } user) {
                    return;
                }

                var result = WishService.DeleteWish(_wish.WishId, user);
                if (!result.Success) {
                    _error = result.Error;
                    return;
                }

                Drafts.Clear();
                await GoBackAsync();
            }, e.ShiftKey);
        }

        private Task AddVendorAsync() => LeaveForAsync("/vendor");

        private Task AddCategoryAsync() => LeaveForAsync("/category");

        /// <summary>Keeps everything typed so far and opens the vendor/category form.</summary>
        private async Task LeaveForAsync(string page) {
            if (_wish == null) {
                return;
            }

            Drafts.Save(DraftKey, _wish, PriceAmount, Currency);
            string returnUrl = IsEdit ? $"/wish/{WishId}" : "/wish";
            string url = $"{page}?returnUrl={Uri.EscapeDataString(returnUrl)}&from=wish";
            if (!await JS.InvokeAsync<bool>("wishstar.nav.go", url)) {
                NavigationManager.NavigateTo(url);
            }
        }

        private async Task GoBackAsync() {
            // Prefer a real "history back" so the wishlist is restored exactly where the user left it.
            if (!await JS.InvokeAsync<bool>("wishstar.nav.back")) {
                NavigationManager.NavigateTo(NavigationHelper.Home, replace: true);
            }
        }

        private async Task ScrollToTopAsync() {
            try {
                await JS.InvokeVoidAsync("scrollTo", new { top = 0, behavior = "smooth" });
            } catch (JSException) {
                // Not critical.
            }
        }
    }
}
