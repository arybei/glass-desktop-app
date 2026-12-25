using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace GlassDesktop
{
    /// Emoji by name for the search. A word finds them; a colon in front shows nothing but emoji.
    internal static class Emoji
    {
        public sealed class One { public string Text, Name; public string[] Words; }
        // Emoji, name; more words for it.
        const string List = @"😀 grinning;smile happy
😃 big smile;happy smile
😄 smile;happy laugh
😁 grin;smile teeth
😆 laughing;haha lol
😅 sweat smile;nervous phew
🤣 rofl;laugh lol rolling
😂 joy;laugh cry lol tears
🙂 slight smile;ok
🙃 upside down;irony
🫠 melting;hot melt
😉 wink;
😊 blush;happy smile
😇 angel;innocent halo
🥰 in love;hearts love
😍 heart eyes;love
🤩 star struck;wow stars
😘 kiss;love
😋 yum;tasty tongue
😛 tongue;
😜 crazy;wink tongue
🤪 zany;crazy silly
🤑 money face;rich dollar
🤗 hug;hugging
🤭 oops;giggle hand
🫢 gasp;shock hand
🤫 shush;quiet secret
🤔 thinking;think hmm
🫡 salute;yes sir
🤐 zipper mouth;secret quiet
🤨 raised eyebrow;suspicious sus
😐 neutral;meh
😑 expressionless;meh
😶 no mouth;silent
😏 smirk;
😒 unamused;meh
🙄 eye roll;rolling eyes
😬 grimace;awkward
🤥 lying;liar pinocchio
😌 relieved;calm
😔 pensive;sad
😪 sleepy;tired
🤤 drooling;drool
😴 sleeping;sleep zzz tired
😷 mask;sick
🤒 sick;ill fever
🤕 hurt;injured bandage
🤢 nauseated;sick gross
🤮 vomit;sick puke
🤧 sneeze;sick cold
🥵 hot face;heat
🥶 cold face;freezing
🥴 woozy;drunk
😵 dizzy;dead
🤯 mind blown;exploding wow
🤠 cowboy;
🥳 party face;birthday celebrate
🥸 disguise;glasses
😎 cool;sunglasses
🤓 nerd;glasses
🧐 monocle;inspect
😕 confused;
😟 worried;
🙁 frown;sad
😮 open mouth;wow
😲 astonished;wow shocked
😳 flushed;embarrassed
🥺 pleading;puppy please
🥹 holding back tears;proud touched
😨 fearful;scared
😰 anxious;sweat
😥 disappointed;sad
😢 cry;sad tear
😭 sob;cry crying loud
😱 scream;scared shock
😖 confounded;
😣 persevering;
😞 sad;disappointed
😓 cold sweat;tired
😩 weary;tired
😫 tired;
🥱 yawn;bored tired
😤 triumph;huff proud
😡 angry;mad rage
😠 mad;angry
🤬 swearing;cursing angry
😈 devil;evil smile
👿 imp;devil angry
💀 skull;dead death
☠️ skull and crossbones;danger death
💩 poop;shit
🤡 clown;
👻 ghost;boo halloween
👽 alien;ufo
🤖 robot;bot ai
🎃 pumpkin;halloween
😺 cat smile;cat
🙈 see no evil;monkey
🙉 hear no evil;monkey
🙊 speak no evil;monkey
❤️ heart;love red
🩷 pink heart;love
🧡 orange heart;love
💛 yellow heart;love
💚 green heart;love
💙 blue heart;love
🩵 light blue heart;love
💜 purple heart;love
🖤 black heart;love
🤍 white heart;love
🤎 brown heart;love
💔 broken heart;sad
❣️ heart exclamation;
💕 two hearts;love
💖 sparkling heart;love
💘 heart arrow;cupid love
💋 kiss mark;lips
💯 hundred;100 perfect
💢 anger;
💥 boom;explosion collision
💫 dizzy star;
💦 sweat drops;water splash
💨 dash;wind fast
💬 speech bubble;chat comment
💭 thought bubble;think
💤 zzz;sleep
👋 wave;hello hi bye
🤚 raised back of hand;
✋ hand;stop high five
🖖 vulcan;spock
👌 ok;okay perfect
🤌 pinched fingers;italian
🤏 pinch;small tiny
✌️ peace;victory
🤞 fingers crossed;luck hope
🫰 finger heart;money
🤟 love you;
🤘 rock on;metal horns
🤙 call me;shaka
👈 point left;left
👉 point right;right
👆 point up;up
👇 point down;down
☝️ index up;one
👍 thumbs up;yes good like
👎 thumbs down;no bad dislike
✊ fist;power
👊 punch;fist bump
👏 clap;applause bravo
🙌 raised hands;hooray praise
🫶 heart hands;love
👐 open hands;
🤝 handshake;deal
🙏 pray;please thanks thank you
✍️ writing;write
💅 nails;nail polish
🤳 selfie;
💪 muscle;strong flex gym
🧠 brain;smart
👀 eyes;look see watching
👁️ eye;
👅 licking;tongue
👄 mouth;lips
👶 baby;
👨 man;
👩 woman;
👴 old man;
👵 old woman;
🤷 shrug;dunno whatever
🤦 facepalm;
🙋 raising hand;question me
🙅 no gesture;no
🙆 ok gesture;
💁 info desk;
👮 police;cop
🕵️ detective;spy
👷 builder;construction worker
🤴 prince;
👸 princess;
🎅 santa;christmas
🧙 wizard;magic
🧛 vampire;
🧟 zombie;
🥷 ninja;
🏃 running;run runner
💃 dancing;dance dancer
🕺 man dancing;dance disco
👫 couple;
👪 family;
🐶 dog;puppy
🐕 dog walking;dog
🐱 cat;kitten
🐭 mouse;
🐹 hamster;
🐰 rabbit;bunny
🦊 fox;
🐻 bear;bearish
🐼 panda;
🐨 koala;
🐯 tiger;
🦁 lion;
🐮 cow;
🐂 bull;bullish ox
🐷 pig;
🐸 frog;pepe
🐵 monkey;
🦍 gorilla;ape
🐔 chicken;
🐧 penguin;
🐦 bird;
🦆 duck;
🦅 eagle;
🦉 owl;
🦇 bat;
🐺 wolf;
🐴 horse;
🦄 unicorn;
🐝 bee;
🐛 bug;
🦋 butterfly;
🐌 snail;slow
🐞 ladybug;
🐢 turtle;slow
🐍 snake;
🦖 dinosaur;trex dino
🐙 octopus;
🦀 crab;
🐟 fish;
🐬 dolphin;
🐳 whale;
🐋 blue whale;whale
🦈 shark;
🐊 crocodile;
🐘 elephant;
🦧 orangutan;ape
🐾 paw prints;paws
🐉 dragon;
🌵 cactus;
🎄 christmas tree;christmas
🌲 tree;evergreen
🌴 palm tree;beach
🌱 seedling;plant grow
🍀 four leaf clover;luck lucky clover
🍁 maple leaf;autumn
🍄 mushroom;
💐 bouquet;flowers
🌷 tulip;flower
🌹 rose;flower
🌸 cherry blossom;flower
🌻 sunflower;flower
🌍 earth;world globe
🌙 moon;night
🌕 full moon;
🌚 new moon face;moon
⭐ star;
🌟 glowing star;star
✨ sparkles;shiny magic
⚡ lightning;zap electric bolt
🔥 fire;flame hot lit
🌪️ tornado;
🌈 rainbow;
☀️ sun;sunny
⛅ partly cloudy;cloud
☁️ cloud;
🌧️ rain;
⛈️ thunderstorm;storm
❄️ snowflake;snow cold winter
⛄ snowman;snow winter
🌊 ocean wave;sea water
💧 droplet;water drop
☔ umbrella;rain
🍎 apple;
🍊 orange;
🍋 lemon;
🍌 banana;
🍉 watermelon;
🍇 grapes;
🍓 strawberry;
🫐 blueberries;
🍒 cherries;cherry
🍑 peach;butt
🍍 pineapple;
🥥 coconut;
🥑 avocado;
🍆 eggplant;
🥔 potato;
🥕 carrot;
🌽 corn;
🌶️ chili;spicy hot
🧄 garlic;
🍞 bread;
🥐 croissant;
🧀 cheese;
🥚 egg;
🍳 cooking;fried egg breakfast
🥓 bacon;
🥩 steak;meat
🍗 chicken leg;
🍔 burger;hamburger
🍟 fries;
🍕 pizza;
🌭 hot dog;
🥪 sandwich;
🌮 taco;
🌯 burrito;
🥗 salad;
🍝 spaghetti;pasta
🍜 ramen;noodles
🍣 sushi;
🍚 rice;
🍦 ice cream;
🍩 donut;
🍪 cookie;
🎂 birthday cake;cake birthday
🍰 cake;
🍫 chocolate;
🍿 popcorn;movie
🍬 candy;sweet
☕ coffee;tea hot
🍵 tea;
🧃 juice;
🥤 soda;drink cup
🍺 beer;
🍻 cheers;beers
🥂 champagne glasses;cheers toast
🍷 wine;
🥃 whisky;drink
🍸 cocktail;
🍾 champagne;celebrate bottle
⚽ football;soccer ball
🏀 basketball;
🏈 american football;
🎾 tennis;
🏓 ping pong;
🥊 boxing;
🏆 trophy;win winner
🥇 gold medal;first winner
🥈 silver medal;second
🥉 bronze medal;third
🎮 game;controller gaming
🕹️ joystick;game
🎲 dice;gamble
🎰 slot machine;gamble casino
🎯 bullseye;target dart
🎨 art;paint palette
🎬 clapper;movie film
🎤 microphone;sing karaoke
🎧 headphones;music
🎵 music;note song
🎶 music notes;music song
🎹 piano;
🎸 guitar;
🎁 gift;present
🎈 balloon;party
🎉 party;tada celebrate confetti
🎊 confetti;party
🎆 fireworks;
🎟️ ticket;
🚗 car;
🏎️ race car;fast
🚓 police car;
🚑 ambulance;
🚚 truck;delivery
🚲 bike;bicycle
✈️ plane;airplane flight travel
🚀 rocket;launch moon ship
🛸 ufo;alien
🚁 helicopter;
⛵ sailboat;boat
🚢 ship;
🚂 train;
⛽ fuel;gas
🚨 siren;alert alarm police
🚧 construction;wip
🏠 house;home
🏢 office;building
🏦 bank;
🏰 castle;
🏖️ beach;vacation
🏝️ island;
🏔️ mountain;snow
🌋 volcano;
🌃 night city;night
🗺️ map;world
📱 phone;mobile
💻 laptop;computer pc
🖥️ desktop computer;pc computer
⌨️ keyboard;
🖱️ computer mouse;
📷 camera;photo
🎥 movie camera;video
📺 tv;television
🔋 battery;
🪫 low battery;tired
🔌 plug;power
💡 light bulb;idea
🔦 flashlight;torch
💰 money bag;money rich
💸 flying money;money spend
💵 dollar;money cash
💶 euro;money
💳 credit card;pay
💎 diamond;gem hands
🪙 coin;money
📈 chart up;stonks growth pump
📉 chart down;loss dump
📊 bar chart;stats
💼 briefcase;work
📅 calendar;date
📌 pin;pushpin
📍 location;map pin
📎 paperclip;
✂️ scissors;cut
📝 memo;note write
✏️ pencil;edit
📚 books;read study
📖 book;read
📦 package;box
📧 email;mail
✉️ envelope;mail letter
📢 loudspeaker;announcement
📣 megaphone;announcement
🔔 bell;notification
🔕 mute bell;silent
🔍 magnifying glass;search find
🔑 key;password
🔒 lock;locked secure
🔓 unlock;open lock
🔨 hammer;tool build
🛠️ tools;fix repair
🔧 wrench;fix tool
⚙️ gear;settings
🔗 link;chain url
🧲 magnet;
🧪 test tube;test science
💊 pill;medicine
💉 syringe;vaccine
🩹 bandage;plaster fix
🔫 water gun;gun
💣 bomb;
🧨 firecracker;dynamite
🔪 knife;
🛡️ shield;protect
⏰ alarm clock;time wake
⏳ hourglass;time wait
⌚ watch;time
🗑️ trash;bin delete
👑 crown;king queen
👓 glasses;
🕶️ sunglasses;cool
👕 shirt;tshirt
👖 jeans;pants
👗 dress;
👟 sneaker;shoe
🧢 cap;hat
🎩 top hat;hat
💍 ring;wedding marry
💄 lipstick;makeup
🎓 graduation;school
✅ check;yes done ok
☑️ checkbox;done
✔️ check mark;yes done
❌ cross;no wrong x
❎ cross button;no
➕ plus;add
➖ minus;
❓ question;question mark
❗ exclamation;important
‼️ double exclamation;
⚠️ warning;caution
🚫 forbidden;no prohibited ban
⛔ no entry;stop
🛑 stop sign;stop
♻️ recycle;
🔞 eighteen;adult
🆕 new;
🆓 free;
🆗 ok button;ok
🆘 sos;help
🔴 red circle;red live
🟠 orange circle;orange
🟡 yellow circle;yellow
🟢 green circle;green online
🔵 blue circle;blue
🟣 purple circle;purple
⚫ black circle;black
⚪ white circle;white
🟥 red square;red
🟩 green square;green
🟦 blue square;blue
➡️ arrow right;right next
⬅️ arrow left;left back
⬆️ arrow up;up
⬇️ arrow down;down
↩️ return arrow;back undo
🔄 refresh;reload sync repeat
🔁 repeat;loop
▶️ play;
⏸️ pause;
⏹️ stop button;stop
🔊 loud;sound volume
🔇 muted;silent mute
♾️ infinity;forever
🏁 checkered flag;finish race
🚩 red flag;flag
🏳️ white flag;surrender
🏴‍☠️ pirate flag;pirate";
        static List<One> _all;
        static List<One> All => _all ?? (_all = List.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l => { var a = l.IndexOf(' '); var b = l.IndexOf(';'); return new One { Text = l.Substring(0, a), Name = l.Substring(a + 1, b - a - 1), Words = l.Substring(b + 1).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries) }; }).ToList());

        /// exact: a whole name or word was typed, not only its beginning. only: nothing else is wanted.
        public static List<One> Find(string text, out bool exact, out bool only)
        {
            text = text.Trim().ToLowerInvariant(); only = text.StartsWith(":", StringComparison.Ordinal) || text.StartsWith("emoji ", StringComparison.Ordinal); exact = false;
            var q = only ? text.Substring(text[0] == ':' ? 1 : 6).Trim(' ', ':').Replace('_', ' ') : text; if (only ? q.Length == 0 : q.Length < 3) return only ? All.Take(40).ToList() : new List<One>();
            int Rank(One e) => e.Name == q ? 5 : e.Words.Contains(q) || e.Name.Split(' ').Contains(q) ? 4 : e.Name.StartsWith(q, StringComparison.Ordinal) ? 3 : e.Words.Any(w => w.StartsWith(q, StringComparison.Ordinal)) || e.Name.Contains(" " + q) ? 2 : 0;
            var l = All.Select(e => new { e, r = Rank(e) }).Where(x => x.r > 0).OrderByDescending(x => x.r).ToList(); exact = l.Count > 0 && l[0].r >= 4; bool full = exact, all = only; return l.Where(x => all || !full || x.r >= 4).Take(all ? 40 : 3).Select(x => x.e).ToList();
        }

        // ---- pictures: WPF draws emoji in one colour, so the coloured layers are taken from the font itself
        static byte[] _font; static GlyphTypeface _face; static int _colr, _cpal; static readonly object Lock = new object();
        static int U16(int at) => _font[at] << 8 | _font[at + 1]; static int U32(int at) => U16(at) << 16 | U16(at + 2);
        /// Any thread. Null when the font has no such picture.
        public static ImageSource Picture(string emoji, Color ink)
        {
            lock (Lock)
            {
                if (_font == null)
                {
                    var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "seguiemj.ttf"); _font = File.ReadAllBytes(file);
                    for (var i = 0; i < U16(4); i++) { var o = 12 + i * 16; var tag = System.Text.Encoding.ASCII.GetString(_font, o, 4); if (tag == "COLR") _colr = U32(o + 8); else if (tag == "CPAL") _cpal = U32(o + 8); }
                }
                if (_colr == 0 || _cpal == 0) return null; var face = new GlyphTypeface(new Uri(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "seguiemj.ttf"))); _face = face;
                ushort g; if (!face.CharacterToGlyphMap.TryGetValue(char.ConvertToUtf32(emoji, 0), out g)) return null; int bases = _colr + U32(_colr + 4), layers = _colr + U32(_colr + 8), lo = 0, hi = U16(_colr + 2) - 1, first = -1, count = 0;
                while (lo <= hi) { var mid = (lo + hi) / 2; var id = U16(bases + mid * 6); if (id == g) { first = U16(bases + mid * 6 + 2); count = U16(bases + mid * 6 + 4); break; } if (id < g) lo = mid + 1; else hi = mid - 1; } if (first < 0) return null;
                var d = new DrawingGroup(); var colours = _cpal + U32(_cpal + 8);
                for (var i = 0; i < count; i++)
                {
                    var at = layers + (first + i) * 4; var c = U16(at + 2); var paint = c == 0xFFFF ? ink : Color.FromArgb(_font[colours + c * 4 + 3], _font[colours + c * 4 + 2], _font[colours + c * 4 + 1], _font[colours + c * 4]);
                    d.Children.Add(new GeometryDrawing(Theme.B(paint), null, face.GetGlyphOutline((ushort)U16(at), 100, 100)));
                }
                var b = d.Bounds; if (b.IsEmpty) return null; var side = Math.Max(b.Width, b.Height) * 1.06; d.Children.Insert(0, new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(b.X + (b.Width - side) / 2, b.Y + (b.Height - side) / 2, side, side)))); var r = new DrawingImage(d); r.Freeze(); return r;
            }
        }
    }
}
