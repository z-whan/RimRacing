# RimRacing — Gameplay Guide

Build circuits, train drivers and manage a formula racing team on the rim. Start in local racing and work your way up to the Formula Rim World Championship (FR).

Drivers handle the racing and overtaking. You choose the line-up, set up each car and call the pit stops. New to racing? Start with the first chapter.

**What’s new**

- **Ride on board.** With the optional IsoRim Waylith mod, enable models and 3D, then click a car to choose Cockpit, T-Cam or Chase. Tail lights and braking sparks also work in the overhead view.
- **Race in your colours.** Pick from 12 liveries and choose matte, satin or gloss in Car Studio. Existing cars keep their colours and pattern choices. Some patterns have new lines and colour blocks.
- **Read Racing Press.** Open FRA on the bottom bar to follow the title fight, close finishes and local races. Manage your subscription in Team operations → FRA annuals.

Back up your save before updating. Existing calendars retain their layouts and active races keep their settings. Growth defaults to 1× in standard careers and 5× in new and existing Quick Start saves.

## 1. Getting your first race car

- **Get your first car:** Build a working, powered comms console and wait for a sponsorship offer from the Frontier Racing Authority (FRA). Accept it to receive a packed Sprint race car and three service kits. If you decline, you can contact the FRA through the comms console later. Completing Basic Race Engineering research also unlocks local racing and lets you manufacture your own cars.
- **Park the car:** Place a free parking spot (3×3 cells) under Architect → RimRacing, then install the car in its centre column.
- **Meet your drivers**　Colonists discover their driving talent at biological age 16. They can then practise and race. Younger colonists can still watch. Select a colonist, open their driver profile and click “ⓘ Ability guide” for details. Local races and free practice do not require a Super Licence.
- **You do not need a circuit yet:** Local race events appear periodically on the world map. Send your drivers there by caravan to enter. Their cars remain parked at your base; there is no need to take them along.

## 2. Building your own circuit

The easiest way is Architect → RimRacing → Circuit planner.

1. **Draw the route:** Click corners on the map in driving order and click the first point again to close the loop. Corners are rounded automatically and the default road width is 7. Click a point to move it and left-click to confirm its new position. Right-click cancels the move and keeps its original position. Click a segment to insert a point or use Alt+click. Right-click a point for Delete, and use Backspace / Shift+Backspace to undo and redo. The panel on the left lists problems with suggested fixes; "Locate" jumps to a problem and "Fix" applies the suggestion. Switch to Pro mode for per-point width, corner type, size and tangent extension.
2. **Timing and pit:** The planner recommends a start straight, gantry and finish line and lays out a modular pit lane. You can pick another straight, move the finish line, reverse the direction, choose the pit side and number of pit service bays, and add gravel run-off and a recommended spectator area.
3. **Pre-check and construction:** "Check" shows whether the circuit can be built, whether it is fit for local events and what it still lacks for Grade 1. "Build" places vanilla blueprints for your colonists in normal play, or builds instantly in god mode. When you revise a built circuit you see what will be added, removed and kept before confirming; other buildings are never demolished automatically.
   Enter starts full construction for a closed circuit and lays the drawn section on an open route. More → Lay road surface only places just the main road. Right-click empty ground to keep the draft and exit, or press Esc for exit options.
4. **Certification and beyond:** When construction is complete the circuit is technically certified automatically (this is not FRA registration). Then use the Decor page to dress it up and the Test run page to start practice.

In Professional mode, right-click a control point and choose Edit point. The controls change its local width and corner immediately. Choose Manual to cycle the type and adjust the size with the buttons or slider, or Auto to solve it again. Undo reverses one entire slider drag. To move the point, click it and preview the new position. Left-click confirms it and right-click returns it to its original position.

The circuit desk shows the current FRA Grade 1 technical and registration status. Open Details › for all eight requirements, measurements and suggested repairs. Once the circuit earns Grade 1 certification and the FRA awards hosting rights, it can host a Formula Rim Grand Prix.

You can also quick-place built-in circuits from the circuit blueprint library, load a template into the planner and change it, or save your own templates (kept in your user data folder and shared by all saves). The "More" menu copies and imports JSON circuit files and copies an "AI-assisted design" prompt; see `Guides/CircuitFormat.en.md` for the format. When you place an imported JSON circuit, the mouse holds the centre of the whole circuit and its facilities, and rotation and mirroring turn around that centre. Hand paving, the continuous sketch and the manual pit lane tools are still available.

**Pit service bays:** New pit lanes are made of pit service bays. Each bay takes 2×5 cells next to the pit fast lane, and the number of bays is how many cars can be serviced at once. The legacy shared pit service box is no longer in the build menu; existing shared boxes keep working. To switch to service bays, remove the old box and plan the pit again.

**Circuit appearance:** A certified circuit shows smoothed road edges, kerbs striped by distance, continuous white lines, grid boxes and pit lane markings. Smoothing changes only the look, never the real track width, and can be turned off under Mod settings → RimRacing → Display.

**Set up a viewing area:** Designate a safe allowed area off the track and assign it as the spectator area. Colonists may watch races as a recreation activity. Inviting particular colonists makes them more likely to watch, but does not force them to interrupt their work.

Keep your first circuit simple and wide, avoiding excessively tight corners. The track is closed to normal traffic during races; keep people and animals off it. Build a pair of linked spectator underpasses if you need a safe route across the circuit. Each entrance sign turns to face its partner, or the adjacent track while unpaired; there is nothing to rotate by hand.

## 3. Entering a race

At home, open the race organiser from the start gantry to run a Club or Open meet. Choose your drivers, cars and lap count. Click a driver’s name or the arrow beside it to change drivers. Choosing the driver in the other seat swaps the two drivers while keeping each car and starting tyre in its original slot. Hover over a yellow guest driver to see why a seat is vacant. Hired drivers represent your team only in FR Grands Prix. Enter away local meets after arriving at the venue.

For a home Grand Prix, open the host panel from the FRA calendar to check hosting requirements and designate a spectator area. Championship entries determine the field and the calendar sets the lap count. The host cannot adjust either.

A complete race weekend usually consists of three stages:

- **Qualifying:** Drivers compete for the fastest single lap. The results determine the starting order for the race; the fastest driver earns pole position.
- **Start:** Drivers take their places on the starting grid according to qualifying results. The race begins when all five red lights go out.
- **Race:** Drivers compete for position over a set number of laps, overtaking and stopping for tyres when necessary. After the finish, review the classification and race history.

Use the race progress bar to advance home events manually. Away events advance on their schedules, with an option to confirm the qualifying results and continue. Keep your drivers fed, rested and fit enough to get into their cars on time.

Click a driver in the standings or left-click a car on the track to open the steering wheel dashboard. It shows speed, gear, position, tyre condition and the gap to the car ahead. Use the buttons on the left to switch drivers, follow a car or centre the camera on it. Team radio is on the right. Click **Collapse** to leave a small wheel on screen, then click the wheel to expand it. Adjust its size under **Mod options → RimRacing → Display**. You can follow rivals and check their tyre age and public strategy, but only your team takes orders. A **red flag** means the race has been suspended or stopped for safety. **DNS** means Did Not Start and **DNF** means Did Not Finish.

## 4. Tyres, strategy and car development

- **Tyres:** Soft (S) offers high grip but wears quickly; Medium (M) balances grip and durability; Hard (H) lasts longer. A pit stop restores tyre grip at the cost of time. Not every race needs a stop.
- **Tyre strategy board**  Preview the reference car at entry, then check your own stints and pit windows on the grid and during the race. You can leave starting tyres, pace and pit calls on automatic independently. C2, C3 and C4 represent hard, medium and soft. C1 and C5 mark the ends of the scale. You can keep racing after nominal life expires. Over +10% means 110% wear. Check grip, the next pit window and traffic as performance continues to fall. In rain at a live venue, check track wetness. Hard and worn tyres lose more grip. Forecasts use current conditions.
- **Race strategy** — By default, the team chooses starting tyres and pit timing. On your driver’s dashboard, click **BOX** and pick the next tyre compound. Use **PUSH**, **NORMAL** or **SAVE** to set the pace. **AUTO** returns both pace and pit decisions to the team. You can also open the detailed race standings and right-click one of your drivers or click the strategy button. Cancel a pit call before the car enters the pit lane. Stops require a working pit lane and service facilities. On the final lap, call the car in before it passes the last usable pit entry. Crossing the finish line in the pit lane ends the race for that car. A tyre change counts if it was completed before the car crossed the line.
- **Three chassis:** Each has its own strengths. A more expensive car is not necessarily faster everywhere.
  - **Sprint:** Entry-level chassis with a straight-line speed advantage.
  - **Launch:** Strong acceleration and braking, suited to circuits with frequent braking and corner exits.
  - **Apex:** Strong cornering grip and downforce, suited to circuits with linked corners.
- **Servicing and development:** Cars wear with use and need race car service kits for servicing. Race engineering research unlocks new chassis and the racing workshop, where you can adjust setups, replace front and rear wings, upgrade the power unit and customise liveries.

The yellow condition mark at 80% leaves 99% of power and drive force available. Each further point of wear costs twice as much performance until the red mark at 60%, where losses become more severe. Rival teams service their cars after any round that leaves them at or below 70%.
- **Driver development**　Open Mod options → RimRacing → Drivers to set the growth rate for this save from 0.5× to 5×. Standard careers start at 1×. Each practice, qualifying session and race uses the rate and personal learning ability in effect at its start. Changes during a session apply to the next one. Actual distance, vehicle wear and licence progress stay the same.

### Engineers and setup

After researching Advanced racing components, open **Research** in the FR tab to reach **Team operations**. Appoint a healthy colonist with good Intellectual and Crafting skills. A vacant post performs below grade 1. Grade 3 is the professional baseline and grade 4 can finish every project.

Enable Research for the race engineer. A new project can start every 4.5 days. Choose a priority, turn on automatic research and give the engineer access to a free racing workshop. Research consumes no materials. Installation needs parts. The cooldown starts when a project finishes. The engineer tries another project if your first choice is blocked. Check the grade needed for the next test, the engineer’s health and their work priorities if progress stalls.

Select a car or an occupied garage and open **Car Studio**. Switch cars at the top. The corner icon at the bottom right expands the preview within Car Studio. Click it again to return. **Engineering & setup** opens even before liveries unlock. Assign fitting, upgrade and service jobs here. Open the car profile at the bottom for performance and settings. Tyres and the helmet in the preview affect only the display.

Drag to orbit the car and inspect the highlights. Save the finish with the livery. Changing a colour preset keeps your finish. Existing liveries start matte. Cars without a personal design use the team finish. The top-down map uses fixed shading. Highlights move with the camera in the studio and in supported 3D views.

Each wing, suspension, transmission and brake strip lights up one position. The centre is neutral. Click grey segments to adjust. Dashes mark unavailable positions. Balanced, Low drag and High downforce reset the whole setup sheet. The power unit lights up one segment per installed level. Purple marks FR levels 4–6. Short gearing helps acceleration out of slow corners. Long gearing favours top speed. Stiffer suspension adds lateral grip at the cost of exit traction.

Choose a track to apply the recommended setup directly to the car. “Auto setup on Grand Prix entry” is on by default and can be turned off for each car. When you confirm an entry, the engineer recommends a setup based on the circuit and the parts fitted. It applies only to that round. Your garage setup stays unchanged. If no engineer or workshop is available, the entry uses the car’s current setup. You can edit the entry from the invitation until travel locks it.

- Front and rear wings are interchangeable. Research extends the range of adjustments. Make power unit kits at a machining table. Research raises the limit from level 3 to 6.
- After unlocking suspension, brakes and transmission, order upgrades for each car. Each level costs 2, 3 and 4 components respectively. Changing settings within those limits costs no extra components.

## 5. From local racing to FR

Local racing has two levels: beginner-friendly **Club meets** and more competitive **Open meets**. Some events charge an entry fee; a podium finish can earn prize money. Eligible home events also count towards your official local racing record. New local meets appear in the vanilla Quests tab, already under way, with the event type, expected field, race distance, entry fee, podium prizes and time left, and a jump to the venue on the world map. A meet starts six hours after your caravan arrives.

Complete an eligible Club meet (at least four cars) or Open meet (at least eight cars), with at least one of your colonists taking the start of the race, and the FRA will notice your team and open the professional racing stage. You do not have to win.

Before entering the Formula Rim championship, you need two things:

- **FRA Super Licence:** By default, each colonist needs three classified finishes and 3 km of race distance in local events, and must be fit to drive. Apply through the FRA's Super Licences tab or the driver profile. The requirements can be adjusted in the mod settings.
- **Championship entry:** Buy an existing team's entry for 5,000 silver through the Teams tab in the FRA window. The sale includes only the right to enter the championship, not the outgoing team's cars, drivers or points. Your entry normally takes effect next season; a setting also allows you to take over during the current season.

## 6. Running your Formula Rim team

New calendars target 8,600 metres per Grand Prix, rounded up to a whole number of laps. Rain, red flags and extra pit stops can keep the race going late into the night.

FR normally holds eight Grands Prix per year, with ten teams and twenty drivers on the grid. The top ten finishers earn points at each round. The season determines the **World Drivers' Champion (WDC)** and **World Constructors' Champion (WCC)**. The championship continues independently even if your colony never enters it.

- **Team management and entry:** Set your team name, abbreviation, colours and regular line-up in team management. Once you hold an entry, submit your championship application and prepare two owned cars parked in valid bays. Fill both seats with licensed colonists, signed drivers or one of each.
- **Round invitations and travel:** Watch for invitations two days before a Grand Prix and confirm your line-up in time. For away Grands Prix, an FRA shuttle transports your colonists. The cars stay parked at your base and cannot be used for conflicting activities until the event ends.
- **Shuttle schedule:** Pack food and make sure your drivers are fed and rested. The shuttle normally arrives at **14:00 on the day before the race**, boarding closes at **06:00 on race day**, and event preparation begins at **08:00**. Older calendars may retain their original schedule. Check the countdown in the calendar. Board manually or enable Auto-board on the shuttle. Drivers who miss the deadline will miss the race. An emergency supply crate is available at the venue, but teams should normally bring their own food. After the race, the shuttle takes the drivers home, and race mileage and mechanical wear are applied to their cars.
- **Host a home Grand Prix:** Build a circuit that meets Grade 1 certification standards, register it with the FRA and apply to host a round. Once awarded a date on the calendar, start the event on race day.

### Driver market and income

Open **Driver market** from the FR tab. Select active drivers or free agents to filter the list. Everyone on the market holds a Super Licence. The FR home page shows up to six team drivers, giving priority to contracted drivers and regulars. Click the small info button beside the FRA title to read the archives. Sign up to two drivers for a given season, then select them in your team line-up or a round invitation. Signed drivers travel independently and already have their racing credentials.

In the off-season, other teams renew contracts, approach rivals’ drivers and sign free agents. The six original free agents enter the shared market in pairs over the next three season changes. Once there, they can develop, change teams and retire. New drivers arrive each year, so a favourite may no longer be available next season. Sign ahead to keep them. Other teams honour contracts and advance bookings you’ve paid for.

- Pay up front. For next season, pay the annual fee plus any transfer compensation. For an immediate start, pay twice the annual fee plus compensation.
- Cancel a future deal for a full refund. Both end-of-season and immediate release cancel and refund a paid renewal. Immediate release during the season returns 30% of the annual fee, prorated by rounds left. The premium and compensation stay paid. Death or long-term inability to race returns the unused portion of base pay. Finish a locked trip before releasing a driver.
- Check contracts and season income under **Team accounts**. A classified team earns a season award based on the constructors’ standings, plus bonuses for podiums.

### Circuit reputation

Grade 1 accepts lengths of 280–550 metres. A valid Grade 1 certificate with FRA registration grants 20 reputation. Each completed official home Grand Prix adds 20, up to a total of 100. Changing the circuit or withdrawing registration removes the certificate points. Hosting history persists and recertifying only restores the 20 points.

Turn on **Publicity** to preview professional guests and the host bonus. Professionals can join from 40 reputation. A Club meet with at least four cars pays a minimum of 5 silver for publicity. An Open with at least eight cars pays at least 15. These minimums apply even at zero reputation. Claim each publicity award once per year. The first eligible home Open in which your team places on the podium pays a separate annual podium prize.

### Racing Press and FRA annuals

After local racing unlocks, open Racing Press from FRA or the FR menu. Choose a year, a Grand Prix or a local race. Standings are provisional until the FRA closes the season. In the annual, click a round on the points chart to read that day's report. The grid chart compares starts and finishes. Positions may have changed many times in between. Select a name to open a driver history or use the footer to check the full classification.

To follow a rival team through the years, click **Team history** at the foot of a Grand Prix report or annual. Above the team’s Grand Prix record, click **Team lineage**. Each season lists the backer, drivers, engineer and car. A new owner may keep the team name and inherit development work on next season’s car. The entry’s honours include its predecessors’ results and can overlap with brand honours. Keep the two totals separate.

Open Team management → Team operations → FRA annuals, or use the button at the top of Racing Press. Click a cover to read an issue. Each colony has its own subscription.

- **Subscribe with alerts** is the default. Keep every annual and receive news of important results and new volumes.
- **Subscribe silently** keeps every annual for you to read in your own time.
- **Unsubscribe** turns off alerts and immediately deletes all but the latest annual. The next issue replaces it. Renewing will not restore deleted issues. Race results, points and honours remain available.

If a compatible RimTalk is active, you can separately opt in under Mod options → RimRacing → General. This is off by default. Recent results, roles, traits and family links may reach the service you configured in RimTalk. Racing Press works offline.

### Cameras and race effects

The overhead view shows rain lights in poor visibility, flashes on lift-off during races and sparks under heavy braking. Under Display, you can switch off braking sparks and tail lights separately. Both views use those settings. In time trials the lights stay steady.

Under Display, Realistic speedometer defaults to 3× the simulated speed. This changes only speed readouts. Performance, distance, mileage and timing stay the same. Turn it off for actual speed.

For 3D, enable Harmony, IsoRim Waylith and RimRacing in that order. Restart the game and enable models and 3D in IsoRim. Left-click a racing car and choose **Cockpit**, **T-Cam** or **Chase** at the top. Swap cars with **Car ahead** and **Car behind**, or choose **Leave** to return to the map. The wheel shows speed, virtual gear, revs, position and tyre condition. Its lights follow engine speed. The buttons are decorative.

## 7. Main menus and settings

- **FRA button on the bottom bar:** View the annual calendar and standings, apply for Super Licences, register teams and certify circuits.
- **FR button on the bottom bar:** Manage your team, car assets, championship entry and race history. Features become available as your career progresses.
- **Mod settings → RimRacing:** Adjust audio, driving and spectator preferences, strategy options, licence requirements and interface appearance. You can also reopen this guide at any time. Updated editions appear once even if you have disabled the guide for new games.
- **Motorsport moods:** Colonists feel better when the colony has a certified track (more so for a Grade 1 track), after a home official meet finishes, when a colonist driver reaches the podium or wins, and after a world title. A repeated event refreshes the mood instead of stacking. Turn it off under Mod settings → RimRacing → General.
- **Quick Start mode:** Enable it before starting a new game to go straight to professional racing. All racing features and race engineering research are unlocked, and you receive a free FR entry, Super Licences for your starting colonists, two Sprint cars and six race car service kits. The calendar is more compact, but you still need to install the cars and submit your line-up. New and existing Quick Start saves default to 5× driver growth. You can change the rate at any time.
