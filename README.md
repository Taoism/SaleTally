# SaleTally

Shows what you really keep from an eBay sale: eBay's fees, sales tax or VAT for the buyer's place, and shipping.
.NET 10, Avalonia, Windows. Country, eBay site, language and your own ZIP code or region are under Settings > Setup.

![SaleTally](screenshots/main.png)

**[Download](https://github.com/Taoism/SaleTally/releases)**: the installer adds a desktop icon and needs no administrator
rights. The zip runs without installing. Windows 10 (1809) or later, 64-bit. The files are not signed, so Windows may warn
about an unknown publisher.

The results are estimates. Check eBay's own pages before you rely on them, and a tax adviser about taxes you owe.
SaleTally is not affiliated with eBay.

## Countries

- **eBay sites with their own fees**: US, UK, Canada, Australia, Germany, France, Italy, Spain, Ireland, Netherlands,
  Belgium, Austria, Poland, Switzerland. Sellers elsewhere use ebay.com.
- **Taxes**: about 190 countries. By state, province or region where the rate differs: US (by ZIP code), Canada, Brazil,
  Spain, Portugal, France, Italy, Germany, Austria.
- **Languages**: English (US and UK), German, Spanish, French, Italian, Dutch, Polish, Portuguese (Brazil and Portugal).
  Other countries get English; the language can be chosen separately.

| Setup | UK business seller | Brazil |
|---|---|---|
| ![Setup](screenshots/setup.png) | ![UK](screenshots/uk-business.png) | ![Brazil](screenshots/brazil.png) |

## Where the numbers come from

| Data | Source | Updated |
|---|---|---|
| ebay.com fees | eBay's "Selling fees" page | One click; reminder every 7 days |
| Fees of other eBay sites | Published fee guides, compared with each other (December 2026) | With each release |
| ebay.com categories | eBay's category list, then eBay's Taxonomy API | Daily, with a free key |
| US sales tax, 24 states | The states' own ZIP code files (Streamlined Sales Tax) | Daily check |
| US sales tax, California | The state's city and county rates (CDTFA), matched to ZIP codes with Census 2020 | Daily check |
| US sales tax, other states | State average (Tax Foundation, July 2026), or ZipTax with a free key | With each release / live |
| European VAT | github.com/ibericode/vat-rates | Daily |
| Other countries, regions | Published rate tables (December 2026) | With each release |

**Why ebay.com fees need a click.** eBay's API has no list of final value fees, and eBay's rules forbid programs from
fetching its pages on their own. So SaleTally opens the real page in a window and reads the fees from it. If eBay rewrites
the page in a way SaleTally does not understand, it keeps the old fees and says so. For the other sites it opens eBay's
page in the browser to compare; "More options" has a box for a different percentage.

**ZIP codes in California** can cover several cities. SaleTally uses the rate that most people living there pay, and shows
the range. ZIP codes used only for post office boxes have no Census area and get the state average.

## Keys (optional, under Settings > Setup)

- **eBay App ID and Cert ID**: free at developer.ebay.com (production keyset). eBay asks new keysets to handle
  "marketplace account deletion" notices; SaleTally stores no eBay user data, so choose the exemption.
- **ZipTax**: free account at zip.tax, 100 lookups a month.

Keys are encrypted for the Windows user in `%LOCALAPPDATA%\SaleTally`.

## Not covered

eBay Store subscriber rates, vehicles, real estate, eBay Live, optional listing upgrades, and items that some places tax
less (clothing, books, food). The import tax limits of each country (such as 135 GBP in the UK) are not checked. eBay may
charge other international fees to ebay.com sellers who live outside the US.

## Building

- `dotnet test tests/SaleTally.Tests`
- `build-release.ps1` makes the installer, the zip and `SHA256SUMS.txt` in `release` (needs Inno Setup 6)
- `tools/DataTool` rebuilds the shipped data: `fees`, `categories`, `taxes`, `california`. `markets.json`,
  `world-tax.json` and the `lang-*.json` files are edited by hand.
- `california` needs a folder with the CDTFA `SalesTaxRates*.xlsx` files, the Census 2020 files `tab20_zcta520_place20_natl`
  as `place.txt` and `tab20_zcta520_county20_natl` as `county.txt`, `blocks.txt` (`ZIP|block` for California, from
  `tab20_zcta520_tabblock20_natl`) and `people.txt` (`block|place code|population`, from the PL 94-171 geographic header).

For tests: `SALETALLY_DATA` moves the data folder, `SALETALLY_FEE_PAGE` opens a saved page instead of eBay's.

## License

[MIT](LICENSE). See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) for the software and data it uses.
