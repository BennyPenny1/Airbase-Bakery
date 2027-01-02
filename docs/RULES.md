# What the site does

The rules the code enforces, in plain words, so that pages, emails and help text can match them. Each group names the code that decides. **Owner decides** marks a rule nobody has settled yet: ask before changing it.

Where a rule and its words disagree, one of them is a bug. Fix it, then update this file.

## Pickup dates and ordering

`PickupScheduleService`, `OrderAmounts`, `CheckoutHolds`, `StoreCalendar`

- Customers see a date when it is shown on the website and is today or later.
- Orders close when the last day to order ends (that whole day counts, by the bakery's clock), when the owner stops orders, or when it sells out. With no last day, they stay open through the pickup day.
- Nobody needs an account, or a confirmed email, to order. A **free** order does need one. So does sending a request, using a hand-picked promo, and earning points.
- Each pickup date is its own order and payment. More orders for the same date are paid and cancelled separately, but are one handover with one confirmation code.
- Amounts start at a bake's smallest order and go up by its set size: smallest 6 in sets of 4 is 6, 10, 14. When too few are left for the smallest order, it is sold out, and those leftovers aren't counted as "left".
- "Most per customer" counts everything someone ordered for the date, in any number of orders, also as a guest with the same email. Cancelling gives it back. Private pickups and custom bakes don't count.
- Nothing in the cart is held. Continuing to checkout holds the bakes for 20 minutes; an unpaid checkout then closes. No page says so, on purpose.
- Customers never pay more than the total they saw. If it went up, they are asked to check it first.
- A sale belongs to a pickup date. An old sale saved on the bake itself is never charged or shown.
- Pausing stops new orders for every pickup date. Requests still come in, and prices already sent can still be paid. **Owner decides.**
- The closed sign hides the whole site until its "Reopens on" day, when the site opens by itself (at midnight, by the bakery's clock), or until the owner turns it off. With TBD ticked, it only opens when the owner turns the sign off.
- Two things get past the closed sign: signing in as the owner (the sign has a link), and the owner's private link, which shows the site as a customer sees it. A customer can sign in, but stays on the sign, with a note that their account will be there when the shop reopens. The pages for signing in stand alone while the sign is up, without the shop's menus.
- The closed sign tells search engines "closed for now" (503), with the day it reopens if there is one, and they can still read `robots.txt` and the sitemap. That only protects the search listing for a day or two. For a longer break, pausing orders keeps the site up.
- A private link can only be made while the sign is up, and is only good for that closing (`VisitorPass`). Once the site has opened, by itself or by the owner, the next closing needs a new link. Changing the sign or its day while closed keeps the link.

## Bakes

`StoreQueries`, `SeasonArchive`, `Index.cshtml.cs`

- **Archived** hides a bake from the catalog and requests. On a pickup date it is shown and sold like any other.
- A bake without a price is never shown to customers.
- Allergens and ingredients can be blank. Wherever a bake's allergens are shown, blank ones say "Not listed for this one. Ask me before you order." (`_Allergens`). Never say every bake lists them.
- The Order page shows the chosen date's lineup. The full catalog is there only when no date is open.
- The homepage shows the open date's bakes. Favorites (5 at most, picked by the owner) are there only when no date is open or orders are paused. Bakes without a photo are left out, unless none has one.
- The homepage shows everyone one approved review at a time, picked at random, under the sign-up for alerts.

## Prices, promos and rewards

`CartPricing`, `Promotions`, `Loyalty`

- A lower price for buying more starts after the first N of a bake that one customer orders for a date. What they add to a paid order keeps counting. So the newest order with a lower price has to be cancelled first.
- One code or reward for each customer and pickup date. They can switch while adding to an order: the new one covers the whole date and the old one is paid back.
- Promos come off after sale and bulk prices. A total under 50 cents becomes free.
- Dollars off with steps: only the highest step reached counts, and every bake in the cart counts toward it. Always say what to spend, not only "up to $15 off".
- A free gift that is on the menu has to be added to the cart.
- A hand-picked promo works only for the people picked, signed in.
- "Once per customer" counts paid orders since the promo's first day. A refund gives the use back.
- The main promo's banner shows only while something it is for can be ordered.
- Points come from what was paid, for each order, rounded down. They can be used from the pickup day, or the day after when the order can still be cancelled that day. Orders paid before the program was turned on never give any.
- The reward is a **free bake**: the cheapest one of any kind in everything ordered for the date. Never call it a free roll. Adding a cheaper bake later moves it there and charges the difference.
- The first-order extra goes only to someone's first paid order ever, guest orders with the same email included. Someone who ordered before the program was turned on doesn't get it.
- Rewards already taken never expire, and still work when the program is off.
- Every sale keeps the price and the cost it was made with, on the website and for payments the owner records. Changing a bake's price, cost, recipe or ingredient prices never changes past sales. Only the owner can, by typing another cost on that one sale.

## Cancelling and refunds

`StripeRefunds`, `PickupPlaces`

- Customers cancel online until the date's last day to cancel, if it has one. After that, orders are final.
- Once someone has paid, the owner can only move that day later. Moving it earlier, or turning cancelling off, isn't allowed.
- Paid private pickups and custom bakes can't be cancelled online. The pay page says, before they pay, that it is final once paid. The owner can still refund any paid order.
- Guests cancel from their order's link, account holders in My orders.
- Calling a date off refunds and emails everyone, private pickups and custom bakes included.
- A refund made in Stripe's own dashboard emails nobody.
- Until Stripe has answered, a refund is "on its way", not "refunded".

## Requests

`CustomRequest.cshtml.cs`, `CustomRequests.cshtml.cs`, `PrivatePickup.cshtml.cs`, `QuoteForm`, `CustomRequestExpiry`

- A **bake request** with only menu bakes is a count for the owner: no price, no order. Anything typed also becomes something to price.
- A request's note can be up to 3,000 characters, or less with a very long list of bakes, so all of it fits on the order.
- A **private pickup** needs a day from today on. No notice is required.
- Each bake can have its own smallest order and set size for private pickups. A blank one is the usual one. Bake requests follow the usual ones. There is no smallest order for a request as a whole, and another amount can be asked for in words.
- Those smallest orders, set sizes and days are for asking. When the owner sets the price she can choose any bake, archived ones too, any amount from 1 to 500, any price from 50 cents, and any day from today on (`QuoteForm`). She only has to say where they pick up, unless it is one of her pickup dates, and by when they pay.
- The owner can also make a private pickup for someone who didn't ask (New private pickup). It starts at waiting for payment, and from then on it is the same as an approved request. They get her own email about it, and on their phone unless she switches that off. When the email she types belongs to an account that confirmed it, it is in that account too. Otherwise it is added when they open the link in that email, signed in with the same address.
- The customer can pay through the whole pay-by day. Then it cancels itself, and only the owner is told.
- Until they open it or close it, a signed-in customer also sees a card on every page that it is approved, with a link to pay. My orders shows it until it is paid. A new price shows the card again. Someone without an account only gets the email.
- A price that is waiting for payment can't be changed. The owner deletes it, which stops its link at once and tells nobody, and makes a new one. While a payment is going through it can't be deleted.
- One that closed unpaid, or that either side said no to, can get a new price. The old link stays dead, and a new one goes out with the new price.
- Requests that never became an order are deleted after 12 months, with their messages and photos.

## Who gets which message

`PickupBroadcastService`, `PromoMailing`, `SeasonMessages`, `DateAnnouncements`, `AutomaticEmails`, `CustomerNotices`, `PhoneNotices`

- **News and offers** (new pickup dates, seasons, promos for everyone) go only to people who signed up, by email, on their phone, or both. Having an account isn't signing up, though the switch starts on when someone creates one. Emails start once they confirm their email. An address typed anywhere else on the site gets an email first, and is only on the list once they say yes. The owner can add people who asked her.
- **Just for one person** (their orders, messages from the owner, promos they were picked for) goes to them whether or not they signed up. The one exception: pressing Unsubscribe in an email also stops picked promos.
- Phone notifications need the site on the phone's home screen.
- The bar that offers to add it is only for people who are signed in. Closing it or tapping Add, once, ends it for that account on every device (`PhoneOffer`). The link in the menu and the footer stays, for everyone.
- For a message the owner sends, a phone shows the email's big heading and message, or for a promo its heading and the offer in short. She can write her own title and text for each one, or not show it on phones at all. Season messages start as email only, and then people who chose only their phone don't get them.
- The owner can change the friendly words of the emails about orders, requests and messages (Notifications, Every email customers get): the big heading, the message under the greeting and the one at the bottom. Blank is the usual words. She can also change the title and text a phone shows, but not turn phones off for them. A message from her shows the message itself, so there only the title is hers. A phone is only for news: something changed that the customer didn't just do, or they need to do something. So "Order confirmed" and "Request received" are only emailed, and a cancelled order goes to phones only when the owner cancels it. She can't change the subject or a fact in the email: when and where, bakes and prices, the code, the day to pay by, the cancel rule, what happens to their money. Account emails and her own can't be changed at all.
- A new date is announced once, when it is on the website and can be ordered from. If it can't be then, the owner has to save it again later.
- A season's message goes once a season: after 9 AM once something can be ordered, right away when turned on during the season, or with Send anyway.
- A promo's email goes after 9 AM on its day, once something can be ordered. Saved on a day it already runs, it goes right away.
- While the shop is closed or paused, none of these go out by themselves.

## Pickup reminders

`PickupReminders`, `ReminderTime`

- Up to 3, all before the pickup: 1 to 5 days before at any time from 5 AM to 10 PM, or on the pickup day 10 minutes to 6 hours before pickup starts. Without a choice, and for guests, one goes the day before at 6 PM.
- One reminder covers everything someone picks up that day. Several due at once make one message.
- None goes for an order placed, or a time chosen, after that time had passed. None goes once pickup has started.
- If pickup hours can't be read as times, the pickup is taken to start at 8 AM.
- Email, phone or both. Phone only, with no phone that can be reached, comes by email.

## Accounts and data

`AccountData`, `PhoneNotices`

- A new account gets an email to confirm its address (`EmailConfirmations`). The link works for a day, and asks for a press of a button. The account pages offer a new one until it is done, also to people who signed up before this existed. Changing the email or the password by an emailed link confirms it too.
- Until then they can sign in, order and send requests. News by email, private pickups the owner makes for their address, and a promo picked for only an address wait. News someone already got keeps coming.
- An email change takes effect when they open the link sent to the new address and press the button.
- A new password silences notifications on other devices until someone signs in there again.
- Deleting an account keeps its orders and paid requests. The rest goes: messages, reviews, unpaid requests, points and unused rewards. An order still to pick up stays, but the site can no longer reach that person about it.
- The privacy notice says orders are kept 6 years. Nothing deletes them yet.

## What the owner sees

- Bake, shopping and label lists count paid orders only.
- Numbers are final once ordering has closed. When the owner stops orders by hand, customers can still cancel until the last day to cancel.
- Financials count every payment. One customer's orders for a date are one order everywhere else.
- An order goes from paid to picked up, or not picked up. There is no "ready".
