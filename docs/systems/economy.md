# Markets, businesses and wealth

[Project index](../../README.md) · [Roadmap](../roadmap.md) · [Primary phase](../phases/03-economy.md)

Each settlement has a local market. Households buy essentials, firms seek inputs and sell output, merchants move goods, and governments later tax and spend. Different prices across distance make [trade](trade.md) possible.

## First market model

- Quote quantities in declared units and cash in integer minor units. Give each wallet and stockpile an owner and location. Initialise balances explicitly.
- Households budget for food, warmth and shelter before discretionary purchases. Record desired, affordable and fulfilled demand separately.
- Sellers reserve available stock. Buyers reserve cash up to their bid. Match compatible orders by price, submission tick and stable ID. For a first model, use the seller's ask for each fill. Release unused reservations.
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
