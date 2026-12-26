# Smart calculator (Quick Search)

Quick Search answers sums, unit and currency conversions, times in other cities and counted days. Enter copies the number (for a time or a date, the time or the date).

## Files

| What | Where |
|---|---|
| The one Quick Search source, and the order of the parsers | `CalculatorSource` in `Services/QuickSearchEngine.cs` |
| Times in other cities, days until or since, dates from now | `Services/DateAndZoneQuery.cs` (cities from `Services/WorldCities.cs`) |
| Units | `Services/UnitConvert.cs` |
| Currencies | `Services/CurrencyQuery.cs`; table, daily fetch and money format in `Services/CurrencyRates.cs` |
| Sums and percentages, also the calculator widget | `Widgets/CalcEngine.cs` |

## Rules

- The parsers run before `CalcEngine`, which reads every `x` as a times sign.
- A comma before exactly three digits separates thousands, any other comma is a decimal point (`1,000+1` is 1001, `1,5+1` is 2.5). Arabic and Persian digits and the Arabic decimal and thousands signs are accepted. A point is always a decimal point.
- A word that is both a unit and a currency code ("kgs", "cup") is the unit unless a second side is written ("100 cup to usd").
- A number alone is not a sum; it takes an operator, `%` or `sqrt`.
- The question words are English. City names are those of the world clock; month names are English or those of the Windows region.
- A unit without a second unit is converted to the units of the Windows region (`Services/RegionUnits.cs`), a temperature to the chosen temperature unit. A currency without a second one goes to the region's currency.
- Volume measures (cup, gallon, pint) are the US ones; bytes are counted in steps of 1024.

## Rates

- `DailyRates.Shared` is the only fetch: `https://api.frankfurter.dev/v2/rates`, at most once a day, after a failure not again for 15 minutes. Quick Search asks only when the text names a currency; the currency widgets ask while they are shown.
- It never blocks a search. The last table answers at once; with none, the row says the rates are coming and Quick Search asks again when the fetch ends.
- The table is kept in `currency-rates.json` in the data folder, with each currency's own day. A converted pair shows the older of its two days. A file of an older version (no days per currency) is fetched again.
- The person's own rate ("1 USD = n CODE") wins over the table's.
