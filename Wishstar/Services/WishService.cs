using Wishstar.Models;

using static Wishstar.Services.ActivityLog;

using static Wishstar.Services.Text;

namespace Wishstar.Services {
    public readonly record struct ServiceResult(bool Success, string? Error) {
        public static ServiceResult Ok() => new(true, null);
        public static ServiceResult Fail(string error) => new(false, error);
    }

    /// <summary>
    /// All validation and mutations for wishes, vendors and categories. Used by both the Blazor pages
    /// and the HTTP API so the rules are enforced in one place.
    /// </summary>
    public static class WishService {
        public const int MaxNameLength = 200;
        public const int MaxDescriptionLength = 4000;
        public const int MaxUrlLength = 2048;
        private const double MaxPrice = 100_000_000;

        private static WishDatabase Db => WishDatabase.Load();

        /// <summary>Only absolute http(s) URLs are allowed (blocks javascript:, data: and similar links).</summary>
        public static bool IsSafeHttpUrl(string? url) {
            return !string.IsNullOrWhiteSpace(url)
                && url.Length <= MaxUrlLength
                && Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri)
                && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
        }

        /// <summary>Adds https:// to links typed without a scheme, e.g. "amazon.de/item".</summary>
        public static string NormalizeUrl(string? url) {
            string trimmed = (url ?? string.Empty).Trim();
            if (trimmed.Length > 0 && !trimmed.Contains("://", StringComparison.Ordinal) && trimmed.Contains('.')) {
                trimmed = "https://" + trimmed;
            }

            return trimmed;
        }

        #region Wishes

        public static ServiceResult AddWish(WishItem input, User actor) {
            var wish = (WishItem)input.Clone();
            if (wish.WishId <= 0 || Db.GetWishById(wish.WishId) != null) {
                wish.WishId = IdGenerator.GetNumericalId();
            }

            // The owner is the logged-in user, unless they add it for another (approved) user and the admin allows that.
            wish.AddedByUserId = null;
            if (wish.UserId > 0 && wish.UserId != actor.UserId) {
                if (!RegistrationService.WishesForOthers || Db.GetUserById(wish.UserId) is not { IsApproved: true }) {
                    return ServiceResult.Fail(T("Wishes can't be added for other people here."));
                }

                wish.AddedByUserId = actor.UserId;
            } else {
                wish.UserId = actor.UserId;
            }

            var validation = Normalize(wish);
            if (!validation.Success) {
                return validation;
            }

            Db.AddWish(wish);
            input.WishId = wish.WishId;
            Log.LogInformation("{User} added wish \"{Name}\" ({WishId}) for {Owner}: {Price:0.00} EUR, {Rating}/5 stars, vendor {Vendor}, category {Category}, {Visibility}, {Alternatives}, {Photo} – {Link}",
                actor, wish.ItemName, wish.WishId, wish.AddedByUserId == null ? "themselves" : Db.GetUserById(wish.UserId)!.ToString(), wish.ItemPrice.EUR, wish.Rating, VendorName(wish.VendorId), CategoryName(wish.CategoryId),
                wish.PrivateItem ? "private" : "public", wish.AlternativesOkay ? "alternatives okay" : "this exact product", wish.ImageName.Length > 0 ? "with photo" : "no photo", wish.ProductLink);
            return ServiceResult.Ok();
        }

        public static ServiceResult UpdateWish(WishItem input, User actor) {
            var existing = Db.GetWishById(input.WishId);
            if (existing == null) {
                return ServiceResult.Fail(T("This wish no longer exists."));
            }

            var wish = (WishItem)input.Clone();
            wish.UserId = existing.UserId;
            wish.AddedByUserId = existing.AddedByUserId;

            var validation = Normalize(wish);
            if (!validation.Success) {
                return validation;
            }

            string previousImage = existing.ImageName;
            Db.UpdateWish(existing.WishId, wish);
            Log.LogInformation("{User} edited wish \"{Name}\" ({WishId}) – {Link}: {Changes}", actor, wish.ItemName, wish.WishId, wish.ProductLink, Changes(
                ("name", existing.ItemName, wish.ItemName),
                ("description", existing.ItemDescription, wish.ItemDescription),
                ("price", Eur(existing.ItemPrice.EUR), Eur(wish.ItemPrice.EUR)),
                ("link", existing.ProductLink, wish.ProductLink),
                ("photo", existing.ImageName, wish.ImageName),
                ("rating", existing.Rating, wish.Rating),
                ("vendor", VendorName(existing.VendorId), VendorName(wish.VendorId)),
                ("category", CategoryName(existing.CategoryId), CategoryName(wish.CategoryId)),
                ("private", existing.PrivateItem, wish.PrivateItem),
                ("alternatives okay", existing.AlternativesOkay, wish.AlternativesOkay)));

            if (!string.IsNullOrEmpty(previousImage) && previousImage != wish.ImageName && !Db.IsImageReferenced(previousImage)) {
                ImageStore.Delete(previousImage);
            }

            return ServiceResult.Ok();
        }

        public static ServiceResult DeleteWish(int wishId, User actor) {
            var wish = Db.GetWishById(wishId);
            if (wish == null) {
                return ServiceResult.Fail(T("This wish no longer exists."));
            }

            Db.DeleteWish(wish);
            Log.LogInformation("{User} deleted wish \"{Name}\" ({WishId}) of {Owner}: {Price:0.00} EUR – {Link}",
                actor, wish.ItemName, wish.WishId, Db.GetUserById(wish.UserId)?.ToString() ?? "unknown user", wish.ItemPrice.EUR, wish.ProductLink);
            if (!string.IsNullOrEmpty(wish.ImageName) && !Db.IsImageReferenced(wish.ImageName)) {
                ImageStore.Delete(wish.ImageName);
            }

            return ServiceResult.Ok();
        }

        // Invariant, so German sessions don't log "45,00".
        private static string Eur(double amount) => amount.ToString("0.00 'EUR'", System.Globalization.CultureInfo.InvariantCulture);

        private static string VendorName(int vendorId) => Db.GetVendorById(vendorId)?.VendorName ?? "–";

        private static string CategoryName(int categoryId) => Db.GetCategoryById(categoryId)?.CategoryName ?? "–";

        private static string CategoryNames(List<int> ids) => ids.Count == 0 ? "all" : string.Join(", ", ids.Select(CategoryName));

        private static ServiceResult Normalize(WishItem wish) {
            wish.ItemName = (wish.ItemName ?? string.Empty).Trim();
            wish.ItemDescription = (wish.ItemDescription ?? string.Empty).Trim();
            wish.ProductLink = NormalizeUrl(wish.ProductLink);
            wish.ImageName = (wish.ImageName ?? string.Empty).Trim();

            if (wish.ItemName.Length == 0) {
                return ServiceResult.Fail(T("Please enter a name for the wish."));
            }

            if (wish.ItemName.Length > MaxNameLength) {
                return ServiceResult.Fail(T("The name can be at most {0} characters long.", MaxNameLength));
            }

            if (wish.ItemDescription.Length > MaxDescriptionLength) {
                return ServiceResult.Fail(T("The description can be at most {0} characters long.", MaxDescriptionLength));
            }

            if (!IsSafeHttpUrl(wish.ProductLink)) {
                return ServiceResult.Fail(T("Please enter a valid product link (starting with https://)."));
            }

            if (wish.ItemPrice == null || double.IsNaN(wish.ItemPrice.EUR) || double.IsInfinity(wish.ItemPrice.EUR)
                || wish.ItemPrice.EUR < 0 || wish.ItemPrice.EUR > MaxPrice) {
                return ServiceResult.Fail(T("Please enter a valid price."));
            }

            if (wish.Rating < 0 || wish.Rating > WishItem.MaxRating) {
                return ServiceResult.Fail(T("The rating must be between {0} and {1} stars.", WishItem.MinRating, WishItem.MaxRating));
            }

            if (wish.ImageName.Length > 0 && !ImageStore.Exists(wish.ImageName)) {
                return ServiceResult.Fail(T("The image could not be found. Please upload it again."));
            }

            if (Db.GetVendorById(wish.VendorId) == null) {
                wish.VendorId = Vendor.GetUnspecified().VendorId;
            }

            if (Db.GetCategoryById(wish.CategoryId) == null) {
                wish.CategoryId = WishCategory.GetUncategorized().CategoryId;
            }

            return ServiceResult.Ok();
        }

        #endregion

        #region Vendors

        public static ServiceResult AddVendor(Vendor input, User actor) {
            var vendor = (Vendor)input.Clone();
            if (vendor.VendorId <= 0 || Db.GetVendorById(vendor.VendorId) != null) {
                vendor.VendorId = IdGenerator.GetNumericalId();
            }

            var validation = Normalize(vendor);
            if (!validation.Success) {
                return validation;
            }

            Db.AddVendor(vendor);
            input.VendorId = vendor.VendorId;
            Log.LogInformation("{User} added vendor \"{Name}\" ({VendorId}) – {Website}, categories: {Categories}", actor, vendor.VendorName, vendor.VendorId, vendor.Website,
                CategoryNames(vendor.CategoryIds));
            return ServiceResult.Ok();
        }

        public static ServiceResult UpdateVendor(Vendor input, User actor) {
            if (input.VendorId == Vendor.GetUnspecified().VendorId) {
                return ServiceResult.Fail(T("The built-in vendor cannot be changed."));
            }

            if (Db.GetVendorById(input.VendorId) is not { } existing) {
                return ServiceResult.Fail(T("This vendor no longer exists."));
            }

            var vendor = (Vendor)input.Clone();
            var validation = Normalize(vendor);
            if (!validation.Success) {
                return validation;
            }

            Db.UpdateVendor(vendor.VendorId, vendor);
            Log.LogInformation("{User} edited vendor \"{Name}\" ({VendorId}): {Changes}", actor, vendor.VendorName, vendor.VendorId,
                Changes(("name", existing.VendorName, vendor.VendorName), ("website", existing.Website, vendor.Website),
                    ("categories", CategoryNames(existing.CategoryIds), CategoryNames(vendor.CategoryIds))));
            return ServiceResult.Ok();
        }

        public static ServiceResult DeleteVendor(int vendorId, User actor) {
            if (vendorId == Vendor.GetUnspecified().VendorId) {
                return ServiceResult.Fail(T("The built-in vendor cannot be deleted."));
            }

            var vendor = Db.GetVendorById(vendorId);
            if (vendor == null) {
                return ServiceResult.Fail(T("This vendor no longer exists."));
            }

            Db.DeleteVendor(vendor);
            Log.LogInformation("{User} deleted vendor \"{Name}\" ({VendorId}) – {Website}", actor, vendor.VendorName, vendor.VendorId, vendor.Website);
            return ServiceResult.Ok();
        }

        private static ServiceResult Normalize(Vendor vendor) {
            vendor.VendorName = (vendor.VendorName ?? string.Empty).Trim();
            vendor.Website = NormalizeUrl(vendor.Website);
            // Only real, existing categories; "Uncategorized" is shown for every vendor anyway.
            vendor.CategoryIds = [.. (vendor.CategoryIds ?? []).Distinct()
                .Where(id => id != WishCategory.GetUncategorized().CategoryId && Db.GetCategoryById(id) != null)];

            if (vendor.VendorName.Length == 0) {
                return ServiceResult.Fail(T("Please enter a vendor name."));
            }

            if (vendor.VendorName.Length > MaxNameLength) {
                return ServiceResult.Fail(T("The vendor name can be at most {0} characters long.", MaxNameLength));
            }

            if (!IsSafeHttpUrl(vendor.Website)) {
                return ServiceResult.Fail(T("Please enter a valid website (starting with https://)."));
            }

            var sameName = Db.GetVendors().FirstOrDefault(v => v.VendorId != vendor.VendorId
                && string.Equals(v.VendorName, vendor.VendorName, StringComparison.OrdinalIgnoreCase));
            if (sameName != null) {
                return ServiceResult.Fail(T("A vendor with this name already exists."));
            }

            return ServiceResult.Ok();
        }

        #endregion

        #region Categories

        public static ServiceResult AddCategory(WishCategory input, User actor) {
            var category = (WishCategory)input.Clone();
            if (category.CategoryId <= 0 || Db.GetCategoryById(category.CategoryId) != null) {
                category.CategoryId = IdGenerator.GetNumericalId();
            }

            var validation = Normalize(category);
            if (!validation.Success) {
                return validation;
            }

            Db.AddCategory(category);
            input.CategoryId = category.CategoryId;
            Log.LogInformation("{User} added category \"{Name}\" ({CategoryId})", actor, category.CategoryName, category.CategoryId);
            return ServiceResult.Ok();
        }

        public static ServiceResult UpdateCategory(WishCategory input, User actor) {
            if (input.CategoryId == WishCategory.GetUncategorized().CategoryId) {
                return ServiceResult.Fail(T("The built-in category cannot be changed."));
            }

            if (Db.GetCategoryById(input.CategoryId) is not { } existing) {
                return ServiceResult.Fail(T("This category no longer exists."));
            }

            var category = (WishCategory)input.Clone();
            var validation = Normalize(category);
            if (!validation.Success) {
                return validation;
            }

            Db.UpdateCategory(category.CategoryId, category);
            Log.LogInformation("{User} edited category \"{Name}\" ({CategoryId}): {Changes}", actor, category.CategoryName, category.CategoryId,
                Changes(("name", existing.CategoryName, category.CategoryName), ("description", existing.CategoryDescription, category.CategoryDescription)));
            return ServiceResult.Ok();
        }

        public static ServiceResult DeleteCategory(int categoryId, User actor) {
            if (categoryId == WishCategory.GetUncategorized().CategoryId) {
                return ServiceResult.Fail(T("The built-in category cannot be deleted."));
            }

            var category = Db.GetCategoryById(categoryId);
            if (category == null) {
                return ServiceResult.Fail(T("This category no longer exists."));
            }

            Db.DeleteCategory(category);
            foreach (var vendor in Db.GetVendors().Where(v => v.CategoryIds.Contains(categoryId))) {
                var updated = (Vendor)vendor.Clone();
                updated.CategoryIds.Remove(categoryId);
                Db.UpdateVendor(updated.VendorId, updated);
            }

            Log.LogInformation("{User} deleted category \"{Name}\" ({CategoryId})", actor, category.CategoryName, category.CategoryId);
            return ServiceResult.Ok();
        }

        private static ServiceResult Normalize(WishCategory category) {
            category.CategoryName = (category.CategoryName ?? string.Empty).Trim();
            category.CategoryDescription = (category.CategoryDescription ?? string.Empty).Trim();

            if (category.CategoryName.Length == 0) {
                return ServiceResult.Fail(T("Please enter a category name."));
            }

            if (category.CategoryName.Length > MaxNameLength) {
                return ServiceResult.Fail(T("The category name can be at most {0} characters long.", MaxNameLength));
            }

            if (category.CategoryDescription.Length > MaxDescriptionLength) {
                return ServiceResult.Fail(T("The description can be at most {0} characters long.", MaxDescriptionLength));
            }

            var sameName = Db.GetCategories().FirstOrDefault(c => c.CategoryId != category.CategoryId
                && string.Equals(c.CategoryName, category.CategoryName, StringComparison.OrdinalIgnoreCase));
            if (sameName != null) {
                return ServiceResult.Fail(T("A category with this name already exists."));
            }

            return ServiceResult.Ok();
        }

        #endregion
    }
}
