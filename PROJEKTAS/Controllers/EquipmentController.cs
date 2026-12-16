using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PROJEKTAS.Data;
using PROJEKTAS.Models;
using PROJEKTAS.ViewModels.Authentication;
using Microsoft.Data.SqlClient;

namespace PROJEKTAS.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = UserRoles.User + "," + UserRoles.Manager + "," + UserRoles.Admin)]
    public class EquipmentController : ControllerBase
    {
        /* private static List<Equipment> equipmentItems = new List<Equipment>
         {
             new Equipment
             {
                 Id = 1,
                 Name = "Akumuliatorinis gręžtuvas",
                 InventoryNumber = "IR-001",
                 Description = "Gręžtuvas su dviem akumuliatoriais ir įkrovikliu.",
                 CategoryId = 1
             },
             new Equipment
             {
                 Id = 2,
                 Name = "Smūginis suktuvas",
                 InventoryNumber = "IR-002",
                 Description = "Akumuliatorinis suktuvas varžtams sukti.",
                 CategoryId = 1
             },
             new Equipment
             {
                 Id = 3,
                 Name = "Diskinis pjūklas",
                 InventoryNumber = "IR-003",
                 Description = "Elektrinis diskinis pjūklas medienai pjauti.",
                 CategoryId = 2
             },
             new Equipment
             {
                 Id = 4,
                 Name = "Siaurapjūklis",
                 InventoryNumber = "IR-004",
                 Description = "Elektrinis siaurapjūklis tiesiems ir lenktiems pjūviams.",
                 CategoryId = 2
             }
         };*/

        private readonly PROJEKTASContext _context;

        public EquipmentController(PROJEKTASContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> GetEquipment(CancellationToken cancellationToken)
        {
            var items = await (
                from equipment in _context.EquipmentItems
                join category in _context.EquipmentCategories
                    on equipment.CategoryId equals category.Id
                orderby equipment.Id descending
                select new
                {
                    equipment.Id,
                    equipment.Name,
                    equipment.InventoryNumber,
                    equipment.Description,
                    equipment.CategoryId,
                    CategoryName = category.Name
                }
            ).ToListAsync(cancellationToken);

            return Ok(items);
        }

        [HttpGet("categories")]
        public async Task<IActionResult> GetCategories(CancellationToken cancellationToken)
        {
            var categories = await _context.EquipmentCategories
                .OrderBy(category => category.Name)
                .Select(category => new
                {
                    id = category.Id,
                    name = category.Name
                })
                .ToListAsync(cancellationToken);

            return Ok(categories);
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<List<Equipment>>> GetEquipmentById(int id)
        {
            var equipment = await _context.EquipmentItems.FindAsync(id);
            if(equipment == null)
            {
                return NotFound();
            }
            return Ok(equipment);
        }

        [Authorize(Roles = UserRoles.Manager + "," + UserRoles.Admin)]
        [HttpPost]
        public async Task<ActionResult<Equipment>> AddEquipment(Equipment newEquipment)
        {
            if (newEquipment == null)
            {
                return BadRequest();
            }

            if (!await _context.EquipmentCategories.AnyAsync(c => c.Id == newEquipment.CategoryId))
            {
                return BadRequest(new { message = "Pasirinkta kategorija neegzistuoja" });
            }

            _context.EquipmentItems.Add(newEquipment);
            if (!await TrySaveEquipmentAsync())
            {
                return Conflict(new { message = "Šis inventorinis numeris jau naudojamas" });
            }

            return CreatedAtAction(nameof(GetEquipmentById), new { id = newEquipment.Id }, newEquipment);
        }

        [Authorize(Roles = UserRoles.Manager + "," + UserRoles.Admin)]
        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateEquipment(int id, Equipment updatedEquipment)
        {
            var equipment = await _context.EquipmentItems.FindAsync(id);
            if (equipment == null)
            {
                return NotFound();
            }

            if (!await _context.EquipmentCategories.AnyAsync(c => c.Id == updatedEquipment.CategoryId))
            {
                return BadRequest(new { message = "Pasirinkta kategorija neegzistuoja" });
            }

            equipment.Name = updatedEquipment.Name;
            equipment.InventoryNumber = updatedEquipment.InventoryNumber;
            equipment.Description = updatedEquipment.Description;
            equipment.CategoryId = updatedEquipment.CategoryId;

            if (!await TrySaveEquipmentAsync())
            {
                return Conflict(new { message = "Šis inventorinis numeris jau naudojamas" });
            }

            return NoContent();
        }

        [Authorize(Roles = UserRoles.Admin)]
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteEquipment(int id, CancellationToken ct)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(ct);
            var equipment = await _context.EquipmentItems
                .FromSqlInterpolated($"SELECT * FROM dbo.EquipmentItems WITH (UPDLOCK, HOLDLOCK) WHERE Id = {id}")
                .SingleOrDefaultAsync(ct);
            if (equipment is null) return NotFound();

            var now = DateTimeOffset.UtcNow;
            var reservations = _context.EquipmentReservations.Where(r => r.EquipmentId == id);
            if (await reservations.BlockingTime().AnyAsync(r => r.EndsAtUtc > now, ct))
                return Conflict(new { message = "Įranga turi vykstančių arba būsimų rezervacijų." });

            await reservations.ExecuteUpdateAsync(update => update
                .SetProperty(r => r.ArchivedEquipmentName, equipment.Name)
                .SetProperty(r => r.ArchivedInventoryNumber, equipment.InventoryNumber)
                .SetProperty(r => r.EquipmentId, (int?)null), ct);

            _context.EquipmentItems.Remove(equipment);
            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return NoContent();
        }

        private async Task<bool> TrySaveEquipmentAsync()
        {
            try
            {
                await _context.SaveChangesAsync();
                return true;
            }
            catch (DbUpdateException ex) when (
                ex.InnerException is SqlException sql &&
                sql.Number == 2601 &&
                sql.Message.Contains("'IX_EquipmentItems_InventoryNumber'"))
            {
                return false;
            }
        }
    }
}
