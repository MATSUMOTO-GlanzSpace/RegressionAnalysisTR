TRUNCATE `sales`;
LOAD DATA INFILE 'C:/xampp/htdocs/sales.csv'
INTO TABLE `sales`
FIELDS TERMINATED BY ',' 
ENCLOSED BY '"'
LINES TERMINATED BY '\n'
IGNORE 1 LINES
(department,primary_item,secondary_item,variety,year,month,sales);

TRUNCATE `units`;
LOAD DATA INFILE 'C:/xampp/htdocs/units.csv'
INTO TABLE `units`
FIELDS TERMINATED BY ',' 
ENCLOSED BY '"'
LINES TERMINATED BY '\n'
IGNORE 1 LINES
(variety,unit);

TRUNCATE `weather`;
LOAD DATA INFILE 'C:/xampp/htdocs/weather.csv'
INTO TABLE `weather`
FIELDS TERMINATED BY ',' 
ENCLOSED BY '"'
LINES TERMINATED BY '\n'
IGNORE 1 LINES
(year,month,average_temperature,maximum_temperature,lowest_temperature,precipitation,sunshine_hours);
