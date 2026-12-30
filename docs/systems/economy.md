# Markets, businesses and wealth

[Project index](../../README.md) · [Roadmap](../roadmap.md) · [Primary phase](../phases/03-economy.md)

Each settlement has a local market. Households buy essentials, firms seek inputs and sell output, merchants move goods, and governments later tax and spend. Different prices across distance make [trade](trade.md) possible.

## First market model

- Quote quantities in declared units and cash in integer minor units. Give each wallet and stockpile an owner and location. Initialise balances explicitly.
- Households budget for food, warmth and shelter before discretionary purchases. Record desired, affordable and fulfilled demand separately.
- Sellers reserve available stock. Buyers reserve cash up to their bid. Match compatible orders by price, submission tick and the keyed tie rule below. For a first model, use the seller's ask for each fill. Release unused reservations.
- Settle local purchases atomically. Update buyer and seller balances and goods ownership together. Record the receipt, tick, price, quantity and parties.
- Publish volume-weighted realised prices, available inventory, bids and unmet demand. If nothing trades, display the last price with its age and current quotes.
- Revise offers weekly using input costs, wages, storage, delivery charges, expected shortages, competition and stock relative to normal sales. Bound the weekly adjustment in data and test sensitivity. Do not create cash to clear demand.

## Firms and investment

A firm tracks owners, cash, property, equipment, employees, input and output stocks, revenue, expenses and obligations. Compare expected sales against wages, inputs, transport and upkeep. A viable opportunity still needs capital, land and an accessible workforce. Repeated profits can fund equipment, hiring or [new premises](settlements.md).

A cash shortfall can trigger reduced shifts, liquidation or closure. Cancel outstanding orders, resolve reservations, pay claims according to the chosen rules, document unpaid amounts, transfer assets and release workers. Preserve transaction history.

## Progression

Barter or commodity exchange can precede coinage in later scenarios. The first release uses a common accounting unit. Add private savings, land and property transfers, inheritance, loans, interest, default, banks, public debt, price indices and inflation once basic balances reconcile.

## Worked check

A household has 53 coins. A baker offers 8 loaves for 6 coins each. The household requests 10. A full available fill leaves the household with 5 coins and 8 loaves, the baker with 48 additional coins, and 2 unmet loaves. Repeat with 17 coins and verify a maximum of 2 loaves.

Trace a poor harvest through [production](production.md), grain stock, flour cost, bread offers, household meals and merchant orders. Verify each link under controlled conditions. Competition or imports may cushion the shock.

## Phase 3 starting rules

These are testable economic defaults. Record their parameters in the versioned scenario data.

- **Money supply.** At P3.1 issue a fixed scenario endowment once to the initial founding households against an opening issuance ledger. A firm receives transferred capital from its owners. Migrants carry existing balances, and newborns draw on household budgets. For v0.1, prohibit additional issuance, credit and automatic bailouts. Test a new firm, household split and ownership transfer against an unchanged world total.
- **Rent.** At P3.3 owner-occupied homes have no rent. For a vacant rental unit, start the monthly ask at 1% of recorded material and labour replacement cost (use scenario reference prices before the first market quotes), rounded down to minor units with a minimum of one. Each vacant month reduce the ask by 5% down to one. At signing, fix the price for twelve months. At renewal reset to the current starting ask. Transfer rent monthly to the owner and track unpaid balances separately. A move closes the lease and preserves arrears. Test a vacant month, renewal and missed payment.
- **Succession.** P3.1 records ownership interests separately from the firm's cash. At death move interests, property and claims to the surviving household. If none remains, an estate holds them for the lowest-ID living adult child, then the settlement custodial account if none exists. Transfer once. P3.5 verifies the firm continues with the same employees, stock, contracts and debts. Close a firm only through the normal insolvency rules.
- **Access.** Resolve otherwise equal food bids and job offers using the [keyed tie rules](../simulation-contract.md). Compare the same repeated ties in forward and reverse enumeration.
