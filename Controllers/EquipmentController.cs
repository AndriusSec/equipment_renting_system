using Microsoft.AspNetCore.Mvc;
using PROJEKTAS.Models;

namespace PROJEKTAS.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class EquipmentController : ControllerBase
    {
        private static List<Equipment> equipmentItems = new List<Equipment>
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
        };

        [HttpGet]
        public ActionResult<List<Equipment>> GetEquipment()
        {
            return Ok(equipmentItems);
        }

        [HttpGet("{id}")]
        public ActionResult<List<Equipment>> GetEquipmentById(int id)
        {
            var equipment = equipmentItems.FirstOrDefault(x => x.Id == id);
            if(equipment == null)
            {
                return NotFound();
            }
            return Ok(equipment);
        }

        [HttpPost]
        public ActionResult<Equipment> AddEquipment(Equipment newEquipment)
        {
            if (newEquipment == null)
            {
                return BadRequest();
            }

            equipmentItems.Add(newEquipment);
            return CreatedAtAction(nameof(GetEquipmentById), new { id = newEquipment.Id }, newEquipment);
        }

        [HttpPut("{id}")]
        public IActionResult UpdateEquipment(int id, Equipment updatedEquipment)
        {
            var equipment = equipmentItems.FirstOrDefault(x => x.Id == id);
            if (equipment == null)
            {
                return NotFound();
            }

            equipment.Id = updatedEquipment.Id;
            equipment.Name = updatedEquipment.Name;
            equipment.InventoryNumber = updatedEquipment.InventoryNumber;
            equipment.Description = updatedEquipment.Description;
            equipment.CategoryId = updatedEquipment.CategoryId;

            return NoContent();
        }

        [HttpDelete("{id}")]
        public IActionResult DeleteEquipment(int id)
        {
            var equipment = equipmentItems.FirstOrDefault(x => x.Id == id);
            if (equipment == null)
            {
                return NotFound();
            }

            equipmentItems.Remove(equipment);
            return NoContent();
        }


    }
}
