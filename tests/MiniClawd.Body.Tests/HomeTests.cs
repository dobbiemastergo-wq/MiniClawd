using MiniClawd.Body;
using MiniClawd.Brain;

namespace MiniClawd.Body.Tests;

public class HomeTests
{
    private readonly HomeArt _art = HomeArt.Load();

    [Fact]
    public void Every_piece_of_furniture_has_art_that_fits_the_room()
    {
        foreach (var item in HomeCatalogue.Furniture)
        {
            Assert.Contains(item.Id, _art.Names);
            var (w, h) = _art.Size(item.Id);
            Assert.InRange(w, 1, HomeCatalogue.RoomWidth / 2);
            var room = item.Layer == ItemLayer.Wall ? HomeCatalogue.WallHeight - 3 : HomeCatalogue.FloorLine;
            Assert.InRange(h, 1, room);
            if (item.Surface is { } top) Assert.InRange(top, 0, h - 1);
        }
        Assert.All(_art.Names, n => Assert.NotNull(HomeCatalogue.Item(n)));
    }

    [Fact]
    public void Furniture_uses_real_moves() =>
        Assert.All(HomeCatalogue.Furniture.SelectMany(f => f.Uses), m => Assert.Contains(m, Moves.All));

    [Fact]
    public void Floor_items_stand_on_the_floor_and_stay_in_the_room()
    {
        var home = new HomeLayout();
        var i = home.Place("bed", 500, -40, _art.Size);
        var bed = home.Items[i];
        var (w, h) = _art.Size("bed");
        Assert.Equal(HomeCatalogue.RoomWidth - w, bed.X);
        Assert.Equal(HomeCatalogue.FloorLine - h, bed.Y);

        home.Move(i, -10, 3, _art.Size);
        Assert.Equal(0, home.Items[i].X);
        Assert.Equal(HomeCatalogue.FloorLine - h, home.Items[i].Y);
    }

    [Fact]
    public void Wall_items_hang_anywhere_on_the_wall_but_not_on_the_floor()
    {
        var home = new HomeLayout();
        var i = home.Place("poster", 20, 6, _art.Size);
        Assert.Equal((20, 6), (home.Items[i].X, home.Items[i].Y));
        home.Move(i, 20, 44, _art.Size);
        var (_, h) = _art.Size("poster");
        Assert.True(home.Items[i].Y + h <= HomeCatalogue.WallHeight - 2);
    }

    [Fact]
    public void Flip_and_remove()
    {
        var home = new HomeLayout();
        home.Place("plant", 10, 0, _art.Size);
        home.Place("lamp", 30, 0, _art.Size);
        home.Flip(0);
        Assert.True(home.Items[0].Flip);
        home.Flip(0);
        Assert.False(home.Items[0].Flip);
        home.Remove(0);
        Assert.Equal("lamp", Assert.Single(home.Items).Id);
    }

    [Fact]
    public void He_finds_the_bed_to_sleep_on_and_can_stand_on_it()
    {
        var home = new HomeLayout();
        Assert.Null(home.SpotFor(Moves.Sleep, _art.Size));
        home.Place("bed", 10, 0, _art.Size);
        var (w, h) = _art.Size("bed");
        var spot = home.SpotFor(Moves.Sleep, _art.Size);
        Assert.NotNull(spot);
        Assert.Equal(10 + w / 2.0, spot.Value.X);
        Assert.Equal(HomeCatalogue.FloorLine - h + 4, spot.Value.Y);
        var surface = Assert.Single(home.Surfaces(_art.Size));
        Assert.Equal(spot.Value.Y, surface.Y);
        Assert.InRange(spot.Value.X, surface.Left, surface.Right);
    }

    [Fact]
    public void Bookshelf_spot_is_on_the_floor_in_front_of_it()
    {
        var home = new HomeLayout();
        home.Place("bookshelf", 40, 0, _art.Size);
        Assert.Equal(HomeCatalogue.FloorLine, home.SpotFor(Moves.Read, _art.Size)!.Value.Y);
        Assert.Empty(home.Surfaces(_art.Size));
    }

    [Fact]
    public void Saved_drawer_reads_back_the_same()
    {
        var home = HomeLayout.Starter(_art.Size);
        home.Wallpaper = "night";
        home.Floor = "grass";
        home.Inside = true;
        home.Flip(1);
        var back = HomeLayout.FromJson(home.ToJson(), _art.Size)!;
        Assert.Equal(home.Wallpaper, back.Wallpaper);
        Assert.Equal(home.Floor, back.Floor);
        Assert.True(back.Inside);
        Assert.Equal(home.Items, back.Items);
    }

    [Fact]
    public void Old_or_broken_files_dont_break_him()
    {
        Assert.Null(HomeLayout.FromJson("{ not json", _art.Size));
        var odd = HomeLayout.FromJson("""{"wallpaper":"lava","floor":"ice","items":[{"id":"spaceship","x":1,"y":1},{"id":"bed","x":9999,"y":0}]}""", _art.Size)!;
        Assert.Equal("cream", odd.Wallpaper);
        Assert.Equal("planks", odd.Floor);
        var bed = Assert.Single(odd.Items);
        Assert.Equal("bed", bed.Id);
        Assert.True(bed.X + _art.Size("bed").W <= HomeCatalogue.RoomWidth);
    }

    [Fact]
    public void Starter_room_has_a_bed_and_paints_without_gaps()
    {
        var home = HomeLayout.Starter(_art.Size);
        Assert.Contains(home.Items, p => p.Id == "bed");
        var room = new uint[HomeCatalogue.RoomWidth * HomeCatalogue.RoomHeight];
        foreach (var night in new[] { false, true })
        {
            _art.PaintRoom(home, room, night);
            Assert.All(room, c => Assert.Equal(0xFFu, c >> 24)); // every pixel solid
        }
        foreach (var paper in HomeCatalogue.Wallpapers)
            foreach (var floor in HomeCatalogue.Floors)
            {
                _art.PaintRoom(new HomeLayout { Wallpaper = paper.Id, Floor = floor.Id }, room, false);
                Assert.All(room, c => Assert.Equal(0xFFu, c >> 24));
            }
    }
}
